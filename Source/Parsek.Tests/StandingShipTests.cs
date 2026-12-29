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
            string body = "Kerbin", float yawDegrees = 0, ConfigNode module = null) => new StandingShipView
        {
            guid = guid, persistentId = pid, body = body,
            latitude = Lat + northMeters * DegPerMeter, longitude = Lon, altitude = Alt + upMeters,
            rotation = new Quaternion(0, (float)Math.Sin(yawDegrees * Math.PI / 360), 0, (float)Math.Cos(yawDegrees * Math.PI / 360)),
            readModule = pose => module,
        };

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
            // A settle within the tolerances is not a move.
            Assert.Equal(StoodOnShipVerdict.Exempt,
                Classify(Lander(Note()), World(View(northMeters: 2.5, upMeters: -2.5, yawDegrees: 2))));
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
                Classify(lander, World(View(northMeters: 10), crate), CratePid, CrateGuid));
            Assert.Equal(StoodOnShipVerdict.BlockerMoved,
                Classify(lander, World(View(), View(CrateGuid, CratePid, northMeters: 10)), CratePid, CrateGuid));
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
                && l.Contains("verdict=BlockerMoved") && l.Contains("reason=moved 10.0m"));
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
