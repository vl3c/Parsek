using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that stood on another ship comes back on it after a rewind while that one is still there
    /// and has not moved (owner ruling 2026-12-28, todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF):
    /// <see cref="CoexistingTreeSiblingSpawn.ClassifyStoodOnShip"/>, the notes it reads and what
    /// carries them.
    /// </summary>
    [Collection("Sequential")]
    public class StandingShipTests : IDisposable
    {
        private const double Radius = 600000.0;
        private const double DegPerMeter = 180.0 / (Math.PI * Radius);
        private const double Lat = -0.1, Lon = -74.83, Alt = 70.0;
        private const string DeckGuid = "aaaaaaaa000000000000000000000001";
        private const string CrateGuid = "aaaaaaaa000000000000000000000002";
        private const string OtherGuid = "aaaaaaaa000000000000000000000003";
        private const uint DeckPid = 7001, CratePid = 7002;

        private readonly List<string> logLines = new List<string>();

        public StandingShipTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            VesselNameStore.ResetForTesting();
            StandingShipCapture.WorldForTesting = null;
            LiveVesselSnapshot.BodyResolverForTesting = null;
        }

        private static StandingPartPose Hinge(string rotation = "(0, 0, 0, 1)") => new StandingPartPose
        {
            partIndex = 3, partName = "hinge.01", moduleName = "ModuleRoboticServoHinge", nth = 0,
            values = { new KeyValuePair<string, string>("servoTransformRotation", rotation) },
        };

        private static StandingShipNote Note(string guid = DeckGuid, bool touching = true, params StandingPartPose[] pose)
        {
            var note = new StandingShipNote
            {
                guid = guid, persistentId = guid == DeckGuid ? DeckPid : CratePid, body = "Kerbin",
                latitude = Lat, longitude = Lon, altitude = Alt, rotation = Quaternion.identity, touching = touching,
            };
            note.pose.AddRange(pose);
            return note;
        }

        private static StandingShipView View(
            string guid = DeckGuid, uint pid = DeckPid, double northMeters = 0, double upMeters = 0,
            string body = "Kerbin", double yawDegrees = 0, double tiltDegrees = 0, ConfigNode module = null) => new StandingShipView
        {
            guid = guid, persistentId = pid, body = body,
            latitude = Lat + northMeters * DegPerMeter, longitude = Lon, altitude = Alt + upMeters,
            rotation = tiltDegrees == 0 ? Turn(Up, yawDegrees) : Turn(Vector3d.Cross(Up, Vector3d.up).normalized, tiltDegrees),
            readModule = pose => module,
        };

        // Straight up where the deck stands, in the body's axes; Vector3d.up is its north pole.
        private static readonly Vector3d Up = new Vector3d(
            Math.Cos(Lat * Math.PI / 180) * Math.Cos(Lon * Math.PI / 180), Math.Sin(Lat * Math.PI / 180),
            Math.Cos(Lat * Math.PI / 180) * Math.Sin(Lon * Math.PI / 180));

        private static Quaternion Turn(Vector3d axis, double degrees)
        {
            Vector3d v = Math.Sin(degrees * Math.PI / 360) * axis;
            return new Quaternion((float)v.x, (float)v.y, (float)v.z, (float)Math.Cos(degrees * Math.PI / 360));
        }

        // A lander that ended so far from the root of the deck it stood on.
        private static Recording LanderAt(double northMeters)
        {
            Recording lander = Lander(Note());
            SurfacePosition end = lander.TerminalPosition.Value;
            end.latitude += northMeters * DegPerMeter;
            lander.TerminalPosition = end;
            TrajectoryPoint last = lander.Points[0];
            last.latitude = end.latitude;
            lander.Points[0] = last;
            return lander;
        }

        private static Recording Lander(params StandingShipNote[] notes) => new Recording
        {
            RecordingId = "lander", TreeId = "tree-lander", VesselName = "Lander", VesselPersistentId = 9001,
            RecordedVesselGuid = OtherGuid, ExplicitStartUT = 100, ExplicitEndUT = 200,
            TerminalStateValue = TerminalState.Landed,
            TerminalPosition = new SurfacePosition
            {
                body = "Kerbin", latitude = Lat, longitude = Lon, altitude = Alt + 3,
                standingShips = notes.Length == 0 ? null : notes.ToList(),
            },
            Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 200, latitude = Lat, longitude = Lon, altitude = Alt + 3, bodyName = "Kerbin" },
            },
        };

        private static StoodOnShipVerdict Classify(
            Recording spawning, IList<StandingShipView> world, uint pid = DeckPid, string guid = DeckGuid,
            SpawningMemberKind kind = SpawningMemberKind.Other, double candidateUT = double.NaN,
            IEnumerable<Recording> recordings = null)
            => CoexistingTreeSiblingSpawn.ClassifyStoodOnShip(
                spawning, kind, pid, guid, world, recordings, Radius, candidateUT, out _);

        private static StandingShipView[] World(params StandingShipView[] ships) => ships;

        // -- The decision ------------------------------------------------------------

        [Fact]
        public void DeckStillThere_IsExempt()
        {
            Assert.Equal(StoodOnShipVerdict.Exempt, Classify(Lander(Note()), World(View())));
        }

        [Theory]
        [InlineData(0.28, 0, 0, true)]
        [InlineData(-0.32, 0, 0, false)]
        [InlineData(1, 0, 0, false)]
        [InlineData(0, 0.18, 0, true)]
        [InlineData(0, 0.22, 0, false)]
        [InlineData(0, -0.18, 0, true)]
        [InlineData(0, -0.22, 0, false)]
        [InlineData(0, 0, 0.9, true)]
        [InlineData(0, 0, 1.1, false)]
        public void DeckUnderTheShip_CountsAsUnmovedOnlyWithinAContact(double north, double up, double yaw, bool exempt)
        {
            Assert.Equal(exempt ? StoodOnShipVerdict.Exempt : StoodOnShipVerdict.BlockerMoved,
                Classify(Lander(Note()), World(View(northMeters: north, upMeters: up, yawDegrees: yaw))));
            // One that only stood beside it has the same limits.
            Assert.Equal(exempt ? StoodOnShipVerdict.Exempt : StoodOnShipVerdict.BlockerMoved, Classify(
                Lander(Note(), Note(CrateGuid, touching: false)),
                World(View(), View(CrateGuid, CratePid, north, up, yawDegrees: yaw)), CratePid, CrateGuid));
        }

        [Theory]
        // 50 m from the deck's root: 0.3 degrees is 0.26 m there, 0.4 degrees 0.35 m.
        [InlineData(50, 0.3, 0, 0, true)]
        [InlineData(50, 0.4, 0, 0, false)]
        // Tilted, the same is height: 0.2 degrees 0.17 m, 0.25 degrees 0.22 m, up and down.
        [InlineData(50, 0, 0.2, 0, true)]
        [InlineData(50, 0, 0.25, 0, false)]
        [InlineData(50, 0, -0.25, 0, false)]
        // Near the root the same turns move it by centimetres.
        [InlineData(5, 0.3, 0, 0, true)]
        [InlineData(5, 0, 0.9, 0, true)]
        // Raised by 0.17 m: a tilt the one way evens it out there, the other way doubles it.
        [InlineData(50, 0, 0.2, 0.17, true)]
        [InlineData(50, 0, -0.2, 0.17, false)]
        public void DeckTurnedOrTilted_IsMeasuredWhereTheShipStood(
            double metersFromRoot, double yaw, double tilt, double up, bool exempt)
        {
            StandingShipView deck = View(upMeters: up, yawDegrees: yaw, tiltDegrees: tilt);
            StoodOnShipVerdict verdict = CoexistingTreeSiblingSpawn.ClassifyStoodOnShip(LanderAt(metersFromRoot),
                SpawningMemberKind.Other, DeckPid, DeckGuid, World(deck), null, Radius, double.NaN, out string reason);
            Assert.True(exempt == (verdict == StoodOnShipVerdict.Exempt), verdict + " " + reason);
        }

        [Theory]
        [InlineData(0.28, 0, true)]
        [InlineData(0.32, 0, false)]
        [InlineData(0, 0.18, true)]
        [InlineData(0, 0.22, false)]
        [InlineData(0, -0.22, false)]
        [InlineData(15, 0, false)]
        public void ShipPutElsewhere_IsNotExempt(double north, double up, bool exempt)
        {
            Recording lander = Lander(Note());
            StoodOnShipVerdict expected = exempt ? StoodOnShipVerdict.Exempt : StoodOnShipVerdict.EndedElsewhere;
            var place = new SurfacePosition
                { body = "Kerbin", latitude = Lat + north * DegPerMeter, longitude = Lon, altitude = Alt + 3 + up };
            Assert.Equal(expected, CoexistingTreeSiblingSpawn.ClassifyStoodOnShip(lander, SpawningMemberKind.Other,
                DeckPid, DeckGuid, World(View()), null, Radius, double.NaN, out _, place));
            // Read from its snapshot when nobody says where.
            lander.VesselSnapshot = new ConfigNode("VESSEL");
            lander.VesselSnapshot.AddValue("lat", place.latitude.ToString("R", CultureInfo.InvariantCulture));
            lander.VesselSnapshot.AddValue("lon", place.longitude.ToString("R", CultureInfo.InvariantCulture));
            lander.VesselSnapshot.AddValue("alt", place.altitude.ToString("R", CultureInfo.InvariantCulture));
            Assert.Equal(expected, Classify(lander, World(View())));
        }

        // -- Another ship forces a move --------------------------------------------

        [Fact]
        public void MovedAsideByAnotherShip_KeepsClearOfTheDeckToo()
        {
            double Metres(double degrees) => degrees / DegPerMeter;
            var shipBox = SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(Vector3.zero, new Vector3(4, 4, 4)), Quaternion.identity, Lat, Lon);
            var deckBox = SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(Vector3.zero, new Vector3(80, 80, 80)), Quaternion.identity, Lat, Lon);
            var deck = new List<LandedSpot> { new LandedSpot(Lat, Lon, deckBox) };
            var crate = new LandedSpot(Lat + 12 * DegPerMeter, Lon, shipBox);
            var none = new List<LandedSpot>();
            var other = new List<LandedSpot> { new LandedSpot(Lat, Lon + 5 * DegPerMeter, shipBox) };

            // Only ships it stood on or beside: it stays where it stood.
            Assert.False(VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, none, deck, Radius, shipBox).Nudged);

            var stoodOn = new List<LandedSpot>(deck) { crate };
            var aside = VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, other, stoodOn, Radius, shipBox);
            Assert.True(aside.Nudged);
            Assert.False(aside.Exhausted);
            foreach (LandedSpot s in stoodOn.Concat(other))
            {
                Assert.True(SpawnCollisionDetector.SurfaceDistance(aside.Latitude, aside.Longitude, s.Lat, s.Lon, Radius)
                    >= SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters);
                Assert.False(SpawnCollisionDetector.LandedFootprintsOverlap(shipBox, s.Footprint,
                    Metres(s.Lon - aside.Longitude), Metres(s.Lat - aside.Latitude),
                    SpawnCollisionDetector.LandedFootprintMarginMeters));
            }
            Assert.Single(other);

            // The nearest place clear of the other ship alone is still on the deck.
            var without = VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, other, none, Radius, shipBox);
            Assert.True(without.Nudged);
            Assert.True(without.NudgeMeters < 40);
            Assert.Equal(without.NudgedForSize, aside.NudgedForSize);
        }

        [Fact]
        public void TwoDeliveriesToOneSpot_StayApart()
        {
            // TSS-3: the first stands on the grass, so the second ended with no note, or, with a
            // ship touched and the first one arriving later, with a note that does not name it.
            Assert.Equal(StoodOnShipVerdict.NotApplicable, Classify(Lander(), World(View())));
            Assert.Equal(StoodOnShipVerdict.BlockerNotNoted,
                Classify(Lander(Note()), World(View(), View(CrateGuid, CratePid)), CratePid, CrateGuid));
        }

        [Fact]
        public void RelaunchOfTheDecksCraft_IsNotTheDeck()
        {
            Assert.Equal(StoodOnShipVerdict.BlockerNotNoted,
                Classify(Lander(Note()), World(View(guid: CrateGuid)), DeckPid, CrateGuid));
            Assert.Equal(StoodOnShipVerdict.BlockerNotNoted,
                Classify(Lander(Note()), World(View()), DeckPid, null));
        }

        [Theory]
        [InlineData(10, 0, 0, "Kerbin")]
        [InlineData(0, 4, 0, "Kerbin")]
        [InlineData(0, -4, 0, "Kerbin")]
        [InlineData(0, 0, 10, "Kerbin")]
        [InlineData(0, 0, 0, "Mun")]
        public void DeckMovedTurnedOrElsewhere_IsNotExempt(double north, double up, float yaw, string body)
        {
            Assert.Equal(StoodOnShipVerdict.BlockerMoved, Classify(Lander(Note()),
                World(View(northMeters: north, upMeters: up, yawDegrees: yaw, body: body))));
        }

        [Fact]
        public void ShipThatStoodBesideTheDeck_CountsOnlyWithTheDeck()
        {
            Recording lander = Lander(Note(), Note(CrateGuid, touching: false));
            StandingShipView crate = View(CrateGuid, CratePid);
            Assert.Equal(StoodOnShipVerdict.Exempt, Classify(lander, World(View(), crate), CratePid, CrateGuid));
            Assert.Equal(StoodOnShipVerdict.TouchedShipGone, Classify(lander, World(crate), CratePid, CrateGuid));
            Assert.Equal(StoodOnShipVerdict.TouchedShipMoved,
                Classify(lander, World(View(northMeters: 1), crate), CratePid, CrateGuid));
            Assert.Equal(StoodOnShipVerdict.BlockerMoved,
                Classify(lander, World(View(), View(CrateGuid, CratePid, northMeters: 1)), CratePid, CrateGuid));
        }

        [Fact]
        public void PoseUnderTheShip_MustReadTheSame()
        {
            Recording lander = Lander(Note(pose: Hinge()));
            ConfigNode Saved(string rotation)
            {
                var node = new ConfigNode("MODULE");
                node.AddValue("servoTransformRotation", rotation);
                return node;
            }
            Assert.Equal(StoodOnShipVerdict.Exempt, Classify(lander, World(View(module: Saved("(0.005, 0, 0, 0.9999)")))));
            Assert.Equal(StoodOnShipVerdict.BlockerMoved, Classify(lander, World(View(module: Saved("(0.7071, 0, 0, 0.7071)")))));
            Assert.Equal(StoodOnShipVerdict.BlockerMoved, Classify(lander, World(View(module: null))));
            Assert.Equal(StoodOnShipVerdict.BlockerMoved, Classify(lander, World(View(module: new ConfigNode("MODULE")))));
            // Noted, but its module saved no such key: nothing proves it stands the same.
            Assert.Equal(StoodOnShipVerdict.BlockerMoved,
                Classify(Lander(Note(pose: Hinge(StandingShipPose.Unreadable))), World(View(module: Saved("?")))));
        }

        [Fact]
        public void OutOfReach_StaysAsBefore()
        {
            StandingShipView[] world = World(View());
            Assert.Equal(StoodOnShipVerdict.NotApplicable, Classify(Lander(Note()), world, kind: SpawningMemberKind.EvaKerbal));
            Assert.Equal(StoodOnShipVerdict.NotApplicable, Classify(Lander(Note()), world, kind: SpawningMemberKind.PlacedPart));
            // A walkback candidate is not the place it stood at.
            Assert.Equal(StoodOnShipVerdict.NotApplicable, Classify(Lander(Note()), world, candidateUT: 190));
            Recording flying = Lander(Note());
            flying.TerminalStateValue = TerminalState.SubOrbital;
            Assert.Equal(StoodOnShipVerdict.NotApplicable, Classify(flying, world));
            // The ship is put back 10 m from the place the note was taken at.
            Recording drivenOn = Lander(Note());
            drivenOn.VesselSnapshot = new ConfigNode("VESSEL");
            drivenOn.VesselSnapshot.AddValue("lat", (Lat + 10 * DegPerMeter).ToString("R", CultureInfo.InvariantCulture));
            drivenOn.VesselSnapshot.AddValue("lon", Lon.ToString("R", CultureInfo.InvariantCulture));
            drivenOn.VesselSnapshot.AddValue("alt", "73");
            Assert.Equal(StoodOnShipVerdict.EndedElsewhere, Classify(drivenOn, world));
        }

        [Fact]
        public void DeckThatParsekPutBack_IsTheDeck()
        {
            // After the rewind the deck is a spawn of its own recording: a new guid and a new pid.
            const string newGuid = "bbbbbbbb000000000000000000000001";
            var deck = new Recording
            {
                RecordingId = "deck", RecordedVesselGuid = DeckGuid, VesselPersistentId = DeckPid,
                SpawnedVesselPersistentId = 8001, VesselSpawned = true,
            };
            StandingShipView[] world = World(View(newGuid, 8001));
            Assert.Equal(StoodOnShipVerdict.Exempt, Classify(Lander(Note()), world, 8001, newGuid, recordings: new[] { deck }));
            Assert.Equal(StoodOnShipVerdict.BlockerNotNoted, Classify(Lander(Note()), world, 8001, newGuid));
            // Adopted under the craft-baked pid, which every launch of the craft shares: a pid alone.
            deck.SpawnedVesselPersistentId = DeckPid;
            Assert.Equal(StoodOnShipVerdict.BlockerNotNoted,
                Classify(Lander(Note()), World(View(newGuid)), DeckPid, newGuid, recordings: new[] { deck }));
        }

        [Fact]
        public void DeckPutBackThroughALink_IsTheDeck()
        {
            const string newGuid = "bbbbbbbb000000000000000000000001";
            Func<string, List<string>> rule = VesselLaunchIdentity.JoinedGuidsRule;
            int rows = VesselLaunchIdentity.LinkRowCount;
            try
            {
                VesselLaunchIdentity.JoinedGuidsRule = g => g == DeckGuid ? new List<string> { newGuid } : null;
                VesselLaunchIdentity.NoteLinkRowsChanged(1);
                Assert.Equal(StoodOnShipVerdict.Exempt, Classify(Lander(Note()), World(View(newGuid, 8001)), 8001, newGuid));
            }
            finally
            {
                VesselLaunchIdentity.JoinedGuidsRule = rule;
                VesselLaunchIdentity.NoteLinkRowsChanged(rows);
            }
        }

        // -- ResolveExemption --------------------------------------------------------

        private static Recording Commit(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            RecordingStore.AddCommittedTreeForTesting(tree);
            rec.MergeState = MergeState.Immutable;
            RecordingStore.AddCommittedInternal(rec);
            EffectiveState.ResetCachesForTesting();
            return rec;
        }

        private static OverlapExemptionScope Resolve(Recording rec, IList<StandingShipView> world, double candidateUT = double.NaN)
            => CoexistingTreeSiblingSpawn.ResolveExemption(rec, DeckPid, DeckGuid, "Deck", "Kerbin",
                Lat, Lon, Radius, "landed-de-overlap", candidateUT, world);

        [Fact]
        public void ResolveExemption_NeverRecordedDeck_ExemptsAndLogs()
        {
            Recording lander = Commit(Lander(Note()));
            Assert.Equal(OverlapExemptionScope.StoodOnShip, Resolve(lander, World(View())));
            Assert.Contains(logLines, l => l.Contains("[INFO][SpawnCollision]")
                && l.Contains(CoexistingTreeSiblingSpawn.StoodOnShipExemptLogLiteral)
                && l.Contains("spawning='Lander'") && l.Contains("blocker='Deck'") && l.Contains("verdict=Exempt"));
            Assert.Equal(OverlapExemptionScope.None, Resolve(lander, World(View()), candidateUT: 190));
        }

        [Fact]
        public void ResolveExemption_MovedDeck_SaysWhy()
        {
            Recording lander = Commit(Lander(Note()));
            Assert.Equal(OverlapExemptionScope.None, Resolve(lander, World(View(northMeters: 10))));
            Assert.Contains(logLines, l => l.Contains("[INFO][SpawnCollision]")
                && l.Contains(CoexistingTreeSiblingSpawn.StoodOnShipNotExemptLogLiteral)
                && l.Contains("verdict=BlockerMoved") && l.Contains("reason=moved 10.00m"));
        }

        [Fact]
        public void ResolveExemption_NoNote_ReadsNoWorldAndSaysNothing()
        {
            Recording lander = Commit(Lander());
            Assert.Equal(OverlapExemptionScope.None, Resolve(lander, World(View())));
            Assert.DoesNotContain(logLines, l => l.Contains("stood on a ship"));
        }

        [Fact]
        public void ResolveExemption_ShipOfTheSameTree_IsLeftToItsOwnRule()
        {
            // The deck is a member of the lander's own tree that now stands elsewhere than recorded.
            Recording lander = Lander(Note());
            Recording deck = Lander();
            deck.RecordingId = "deck";
            deck.VesselPersistentId = DeckPid;
            deck.RecordedVesselGuid = DeckGuid;
            TrajectoryPoint last = deck.Points[0];
            last.latitude += 50 * DegPerMeter;
            deck.Points[0] = last;
            deck.TerminalPosition = null;
            var tree = new RecordingTree { Id = lander.TreeId, TreeName = "Lander", RootRecordingId = lander.RecordingId };
            foreach (Recording r in new[] { lander, deck })
            {
                r.MergeState = MergeState.Immutable;
                tree.Recordings[r.RecordingId] = r;
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in new[] { lander, deck }) RecordingStore.AddCommittedInternal(r);
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(OverlapExemptionScope.None, Resolve(lander, World(View())));
            Assert.Contains(logLines, l => l.Contains("verdict=" + TreeSiblingOverlapVerdict.Displaced));
            Assert.DoesNotContain(logLines, l => l.Contains("stood on a ship"));
        }

        // -- On a floating ship --------------------------------------------------------

        // A ship that ended Splashed with its root 6 m above the sea, on a deck 3 m above it.
        private static Recording OnFloatingDeck(params StandingShipNote[] notes)
        {
            foreach (StandingShipNote n in notes) n.altitude = 3;
            Recording plane = Lander(notes);
            plane.TerminalStateValue = TerminalState.Splashed;
            SurfacePosition end = plane.TerminalPosition.Value;
            end.altitude = 6;
            end.situation = SurfaceSituation.Splashed;
            plane.TerminalPosition = end;
            plane.VesselSnapshot = new ConfigNode("VESSEL");
            plane.VesselSnapshot.AddValue("lat", Lat.ToString("R", CultureInfo.InvariantCulture));
            plane.VesselSnapshot.AddValue("lon", Lon.ToString("R", CultureInfo.InvariantCulture));
            plane.VesselSnapshot.AddValue("alt", "6");
            return Commit(plane);
        }

        private static List<StandingShipView> SeaWorld(params StandingShipView[] ships)
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", Radius, 3.5316e12);
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = kerbin;
                return name == "Kerbin";
            };
            foreach (StandingShipView v in ships) v.altitude += 3 - Alt;
            var world = ships.ToList();
            StandingShipCapture.WorldForTesting = () => world;
            return world;
        }

        // What the flight's and the Space Center's end spawn, and the chain tip's, put the ship at;
        // and whether the deck then blocks it there.
        private static void AssertPutAt(Recording plane, double expectedAlt, OverlapExemptionScope expected)
        {
            VesselSpawner.ResolveSpawnPosition(plane, 4, plane.Points[0], out double lat, out double lon, out double alt);
            Assert.Equal(Lat, lat);
            Assert.Equal(expectedAlt, alt);
            Assert.Equal(expectedAlt, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(
                plane, false, "Kerbin", Lat, Lon, 6, -200, "chain tip 'plane'"));
            Assert.Equal(expected, CoexistingTreeSiblingSpawn.ResolveExemption(plane, DeckPid, DeckGuid, "Deck", "Kerbin",
                Lat, Lon, Radius, "landed-de-overlap",
                spawnPlace: new SurfacePosition { body = "Kerbin", latitude = lat, longitude = lon, altitude = alt }));
        }

        [Fact]
        public void FloatingDeckStillThere_KeepsTheRecordedHeightAndIsExempt()
        {
            SeaWorld(View());
            AssertPutAt(OnFloatingDeck(Note()), 6, OverlapExemptionScope.StoodOnShip);
            Assert.Contains(logLines, l => l.Contains("[INFO][SpawnCollision] Splashed end on a ship: site=endpoint")
                && l.Contains("keepsHeight=True verdict=Exempt"));
            Assert.DoesNotContain(logLines, l => l.Contains("Clamped altitude for SPLASHED"));
        }

        [Theory]
        [InlineData(1, 0, "TouchedShipMoved")]
        [InlineData(0, 0.22, "TouchedShipMoved")]
        [InlineData(0, -0.22, "TouchedShipMoved")]
        [InlineData(double.NaN, 0, "TouchedShipGone")]
        public void FloatingDeckMovedOrGone_GoesToTheSeaAndIsPushedAside(double north, double up, string why)
        {
            if (double.IsNaN(north)) SeaWorld(View(CrateGuid, CratePid));
            else SeaWorld(View(northMeters: north, upMeters: up));
            AssertPutAt(OnFloatingDeck(Note()), 0, OverlapExemptionScope.None);
            Assert.Contains(logLines, l => l.Contains("keepsHeight=False verdict=" + why));
            Assert.Contains(logLines, l => l.Contains("Clamped altitude for SPLASHED spawn #4 (Lander): 6.0 -> 0"));
        }

        // The deck of the same flight, both ending at the scene change, and the plane put back first.
        // Red before: it went to the sea level and the deck was put round it.
        [Theory]
        [InlineData("due", true)]
        [InlineData("ended after it", false)]
        [InlineData("another flight", false)]
        [InlineData("another ship", false)]
        [InlineData("sank", false)]
        [InlineData("given up", false)]
        [InlineData("put back and gone", false)]
        [InlineData("flew on", false)]
        public void FloatingDeckOfTheSameFlight_StillToBePutBack_KeepsTheRecordedHeight(string deck, bool keeps)
        {
            SeaWorld(View(CrateGuid, CratePid));
            Recording plane = OnFloatingDeck(Note());
            var below = new Recording
            {
                RecordingId = "deck", TreeId = plane.TreeId, VesselName = "Deck", VesselPersistentId = DeckPid,
                RecordedVesselGuid = DeckGuid, ExplicitStartUT = 100, ExplicitEndUT = 200.5,
                TerminalStateValue = TerminalState.Splashed,
            };
            switch (deck)
            {
                case "ended after it": below.ExplicitEndUT = 260; break;
                case "another flight": below.TreeId = "tree-deck"; break;
                case "another ship": below.RecordedVesselGuid = CrateGuid; break;
                case "sank": below.TerminalStateValue = TerminalState.Destroyed; break;
                case "given up": below.SpawnAbandoned = true; break;
                case "put back and gone": below.VesselSpawned = true; break;
                case "flew on": below.ChildBranchPointId = "bp"; break;
            }
            Commit(below);
            Assert.Equal(keeps ? 6 : 0, VesselSpawner.ResolveSplashedEndAltitude(
                plane, "Kerbin", Lat, Lon, 6, -200, 4, "test"));
            Assert.Contains(logLines, l => l.Contains("Splashed end on a ship") && l.Contains(keeps
                ? "keepsHeight=True verdict=TouchedShipDue reason=the ship below is put back after this one, rec=deck"
                : "keepsHeight=False verdict=TouchedShipGone"));
        }

        [Fact]
        public void SplashedWithoutANote_GoesToTheSeaAndNeverReadsTheWorld()
        {
            SeaWorld(View());
            Recording plane = OnFloatingDeck();
            StandingShipCapture.WorldForTesting = () => throw new InvalidOperationException("world read");
            AssertPutAt(plane, 0, OverlapExemptionScope.None);
            Assert.DoesNotContain(logLines, l => l.Contains("Splashed end on a ship"));
        }

        [Fact]
        public void FloatingDeck_KeepsNoHeightAtAnyOtherPlace()
        {
            SeaWorld(View());
            Recording plane = OnFloatingDeck(Note());
            double At(double north, double alt) => VesselSpawner.ResolveSplashedEndAltitude(
                plane, "Kerbin", Lat + north * DegPerMeter, Lon, alt, -200, 4, "test");
            Assert.Equal(6, At(0, 6));
            Assert.Equal(0, At(15, 6));
            Assert.Equal(0, At(0, 20));
            Assert.Equal(-5, At(0, -5));
            Assert.Equal(0, At(0, double.NaN));
            // Any other ship there that was not noted does not change the height; it forces the move.
            SeaWorld(View(), View(CrateGuid, CratePid));
            Assert.Equal(6, At(0, 6));
        }

        [Fact]
        public void EverySplashedSpawnAtTheEnd_AsksTheSharedDecision()
        {
            string Code(string folder, string file) => SourceScanText.ReadCode(Path.Combine(SourceRoot(), folder, file));
            string eor = Code("Controllers", "VesselSpawner.EndOfRecording.cs");
            string ksc = Code("Controllers", "ParsekKSC.cs"), ghoster = Code("Ghost", "VesselGhoster.cs");
            // The plain rule is asked by the shared decision, the walkback and the de-overlap, no more.
            Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(eor, @"\bResolveSplashedSpawnAltitude\(").Count);
            foreach (string code in new[] { ksc, ghoster }) Assert.DoesNotContain("ResolveSplashedSpawnAltitude(", code);
            Assert.Contains("VesselSpawner.ResolveSpawnPosition(", ksc);
            Assert.Contains("VesselSpawner.ResolveSpawnPosition(", ghoster);
            Assert.Contains("VesselSpawner.ResolveSplashedEndAltitude(", ghoster);
        }

        // -- The pose ----------------------------------------------------------------

        [Theory]
        [InlineData("0.5", "0.51", true)]
        [InlineData("0.5", "0.6", false)]
        [InlineData("90", "90.8", true)]
        [InlineData("90", "92", false)]
        [InlineData("(0, 0, 0, 1)", "(0, 0, 0, -1)", true)]
        [InlineData("(0, 0, 1)", "(0, 0, -1)", false)]
        [InlineData("(0, 0, 1)", "0, 0, 1", true)]
        [InlineData("(0, 0, 1)", "0", false)]
        [InlineData("EXTENDED", "Extended", true)]
        [InlineData("EXTENDED", "RETRACTED", false)]
        [InlineData("EXTENDED", null, false)]
        [InlineData("?", "?", false)]
        [InlineData("NaN", "0", false)]
        public void SameValue_NumbersWithinTheToleranceTextExactly(string noted, string now, bool same)
        {
            Assert.Equal(same, StandingShipPose.SameValue(noted, now));
        }

        private static T Bare<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        [Fact]
        public void KeysOf_TheModulesThatMoveColliders()
        {
            List<string> Keys(object module) => StandingShipPose.KeysOf(module, module.GetType().Name, new[] { module.GetType().Name });
            Assert.Equal(new[] { "servoTransformPosition", "servoTransformRotation" },
                Keys(Bare<Expansions.Serenity.ModuleRoboticServoHinge>()));
            Assert.Equal(new[] { "animTime" }, Keys(Bare<ModuleAnimateGeneric>()));
            Assert.Equal(new[] { "deployState" }, Keys(Bare<ModuleDeployableSolarPanel>()));
            Assert.Equal(new[] { "targetAngle" }, Keys(Bare<ModuleDockingNode>()));
            Assert.Null(Keys(Bare<ModuleEngines>()));
        }

        [Fact]
        public void KeysOf_AModsDeployModule_IsItsStateField()
        {
            ModPartModuleRow row = ModPartModuleTable.Rows.First(r => r.family == ModPartStateFamily.Deploy
                && r.AppliesTo(new[] { r.moduleName }) && !string.IsNullOrEmpty(r.stateField));
            Assert.Contains(row.stateField, StandingShipPose.KeysOf(new object(), row.moduleName, new[] { row.moduleName }));
        }

        private sealed class SmokePipeStub
        {
            public string animationName = "rise";
        }

        /// <summary>The smoke of Pathfinder's pipe moves no collider; the pipe does.</summary>
        [Fact]
        public void KeysOf_TheSmokePipe_LeavesTheSmokeOut()
            => Assert.Equal(new[] { "isDeployed" }, StandingShipPose.KeysOf(
                new SmokePipeStub(), ModPartModuleTable.CoolingTower, new[] { ModPartModuleTable.CoolingTower }));

        private sealed class JointStub
        {
            public string rotationMeshName = "arm", meshTransformName = "boom";
        }

        /// <summary>Wild Blue's joints and booms can stop short of their target.</summary>
        [Theory]
        [InlineData("WBIRotationController", "currentRotationAngle")]
        [InlineData("WBITranslationController", "currentPosition")]
        public void KeysOf_AJointThatCanStopOnTheWay_IsWhereItStands(string module, string key)
            => Assert.Equal(new[] { key }, StandingShipPose.KeysOf(new JointStub(), module, new[] { module }));

        // -- What is saved -----------------------------------------------------------

        [Fact]
        public void Codec_RoundTrips()
        {
            var end = Lander(Note(pose: Hinge()), Note(CrateGuid, touching: false)).TerminalPosition.Value;
            end.standingShips[0].rotation = new Quaternion(0.1f, -0.2f, 0.3f, 0.927f);
            var node = new ConfigNode("TERMINAL_POSITION");
            SurfacePosition.SaveInto(node, end);
            List<StandingShipNote> read = SurfacePosition.LoadFrom(node).standingShips;

            Assert.Equal(2, read.Count);
            StandingShipNote deck = read[0];
            Assert.Equal(DeckGuid, deck.guid);
            Assert.Equal(DeckPid, deck.persistentId);
            Assert.Equal("Kerbin", deck.body);
            Assert.Equal(Lat, deck.latitude);
            Assert.Equal(Lon, deck.longitude);
            Assert.Equal(Alt, deck.altitude);
            Assert.Equal(end.standingShips[0].rotation, deck.rotation);
            Assert.True(deck.touching);
            StandingPartPose hinge = Assert.Single(deck.pose);
            Assert.Equal(3, hinge.partIndex);
            Assert.Equal("hinge.01", hinge.partName);
            Assert.Equal("ModuleRoboticServoHinge", hinge.moduleName);
            Assert.Equal(0, hinge.nth);
            Assert.Equal(new KeyValuePair<string, string>("servoTransformRotation", "(0, 0, 0, 1)"), Assert.Single(hinge.values));
            Assert.Equal(CrateGuid, read[1].guid);
            Assert.False(read[1].touching);
            Assert.Empty(read[1].pose);
        }

        [Fact]
        public void Codec_NoNote_WritesAndReadsNothing()
        {
            var node = new ConfigNode("TERMINAL_POSITION");
            SurfacePosition.SaveInto(node, Lander().TerminalPosition.Value);
            Assert.Empty(node.GetNodes());
            Assert.Null(SurfacePosition.LoadFrom(node).standingShips);
        }

        [Theory]
        [InlineData("lat")]
        [InlineData("guid")]
        [InlineData("touching")]
        public void Codec_ANoteThatCannotBeRead_DropsAll(string key)
        {
            var node = new ConfigNode("TERMINAL_POSITION");
            SurfacePosition.SaveInto(node, Lander(Note(), Note(CrateGuid, false)).TerminalPosition.Value);
            node.GetNodes(StandingShipNotes.NodeName)[1].RemoveValue(key);
            Assert.Null(SurfacePosition.LoadFrom(node).standingShips);
            Assert.Contains(logLines, l => l.Contains("[WARN][SpawnCollision]") && l.Contains("dropped"));
        }

        [Fact]
        public void SavedRecording_KeepsItsNotes()
        {
            RecordingBuilder builder = new RecordingBuilder("Lander")
                .WithTerminalPosition("Kerbin", Lat, Lon, Alt).WithShipsAtEnd(Note(pose: Hinge()));
            var written = new Recording { RecordingId = "r", TerminalPosition = builder.GetTerminalPosition() };
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, written);
            var read = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, read);
            Assert.Equal(DeckGuid, Assert.Single(read.TerminalPosition.Value.standingShips).guid);
        }

        // -- What carries and what clears --------------------------------------------

        [Fact]
        public void MergeAndSplit_TheNotesGoWithTheEnd()
        {
            Recording a = Lander(), b = Lander(Note());
            a.TerminalPosition = null;
            b.RecordingId = "tail";
            RecordingOptimizer.MergeInto(a, b);
            Assert.Equal(DeckGuid, Assert.Single(a.TerminalPosition.Value.standingShips).guid);

            Recording whole = Lander(Note());
            whole.Points = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++) whole.Points.Add(new TrajectoryPoint { ut = 100 + 10 * i, bodyName = "Kerbin" });
            whole.TrackSections = new List<TrackSection>
            {
                new TrackSection { startUT = 100, endUT = 150, environment = SegmentEnvironment.Atmospheric },
                new TrackSection { startUT = 150, endUT = 200, environment = SegmentEnvironment.SurfaceStationary },
            };
            Recording tail = RecordingOptimizer.SplitAtSection(whole, 1);
            Assert.Null(whole.TerminalPosition);
            Assert.Equal(DeckGuid, Assert.Single(tail.TerminalPosition.Value.standingShips).guid);
        }

        [Fact]
        public void Capture_NoShip_IsNoNote()
        {
            Assert.Null(StandingShipCapture.Capture(null));
        }

        [Fact]
        public void EndOfRecording_TakesTheNote()
        {
            string code = SourceScanText.ReadCode(Path.Combine(SourceRoot(), "Controllers", "ParsekFlight.TerminalOrbit.cs"));
            int at = code.IndexOf("void CaptureTerminalPosition(", StringComparison.Ordinal);
            Assert.True(at >= 0);
            Assert.Contains("standingShips = StandingShipCapture.Capture(vessel)", code.Substring(at));
        }

        private static string SourceRoot() => Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
    }
}
