using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The vessels and the flags of the shared state, read from the player's own model (multiplayer R3E-14;
    /// design 6.1, 7.7). Which vessels stand and until when is <see cref="StandWindowQueryTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class RaceExportStandsTests : IDisposable
    {
        private const string Hash = "00ff00ff00ff00ff";
        private readonly List<string> logLines = new List<string>();

        public RaceExportStandsTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            GhostPlaybackLogic.SetBodyRadiusOverrideForTesting(body => body == "Mun" ? 200000 : double.NaN);
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            VesselNameStore.ResetForTesting();
            StandWindowQuery.ResetForTesting();
            RemovedReplayFlags.ResetForTesting();
            GhostPlaybackLogic.SetBodyRadiusOverrideForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording Flight(string id, double start, double end, TerminalState ending = TerminalState.Landed, string type = "Lander", uint pid = 7)
        {
            var snapshot = new ConfigNode("VESSEL");
            if (type != null)
                snapshot.AddValue("type", type);
            snapshot.AddValue("sit", "LANDED");
            return new Recording
            {
                RecordingId = id, VesselName = "Ship", ExplicitStartUT = start, ExplicitEndUT = end, MergeState = MergeState.Immutable,
                PrecHash = Hash, GhostSnapshotHash = Hash, TerminalStateValue = ending, VesselSnapshot = snapshot, VesselPersistentId = pid,
            };
        }

        private static RecordingTree AddTree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = "Tree " + id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
            {
                rec.TreeId = id;
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
            return tree;
        }

        private static PublicState Snapshot()
        {
            PublicStateResult result = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false).Snapshot(null);
            Assert.Null(result.NotReadyReason);
            return result.Shared;
        }

        private static string Leftovers()
        {
            return string.Join(", ", Snapshot().Leftovers.Select(l => l.RecordingId + " " + l.FromUT + "-" + l.UntilUT + " " + l.TypeName));
        }

        private static string Flags()
        {
            return string.Join(", ", Snapshot().Flags.Select(f => f.RecordingId + " " + f.SiteName + " " + f.UT + "-" + f.PickupUT));
        }

        // ------------------------------------------------------------------ the vessels

        [Fact]
        public void AStation_IsSharedWithItsType_AndGoesWithTheFlightThatEndsIt()
        {
            AddTree("t1", Flight("a", 10, 20, TerminalState.Orbiting, "Station"));
            Assert.Equal("a 20- Station", Leftovers());
            Ledger.AddAction(new GameAction { ActionId = "x", Type = GameActionType.VesselEnded, RecordingId = "a", UT = 90 });
            Assert.Equal("a 20-90 Station", Leftovers());
        }

        [Fact]
        public void WhatOtherShipsBrokeOffIt_IsSharedWithItsDate_ByTheNumbersOfTheSharedCraft()
        {
            string Lost() => string.Join(", ", (Snapshot().Leftovers.Single().Lost ?? new List<StandingLoss>()).Select(l => l.UT + ": " + string.Join(" ", l.Parts)));
            void Hit(double ut, params uint[] uids) => Ledger.AddAction(new GameAction
            {
                ActionId = "hit" + ut + uids[0], Type = GameActionType.VesselDamaged, RecordingId = "other", LostRecordingId = "a", UT = ut, LostPartUids = uids.ToList(),
            });
            Recording station = Flight("a", 10, 20, TerminalState.Orbiting, "Station");
            station.VesselSnapshot.AddValue("root", "0");
            for (int i = 1; i <= 5; i++)
            {
                ConfigNode part = station.VesselSnapshot.AddNode("PART");
                part.AddValue("uid", (100 + i).ToString(CultureInfo.InvariantCulture));
                part.AddValue("persistentId", (7000 + i).ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", i == 5 ? "3" : "0");        // the last hangs on the fourth
            }
            AddTree("t1", station);
            Assert.Equal("", Lost());
            Hit(60, 104);
            Hit(40, 102);
            Hit(40, 103);
            Hit(50, 999);       // not in the craft as it was saved
            Hit(15, 101);       // before its flight was over: its own recording shows that
            Assert.Equal("40: 7002 7003, 60: 7004 7005", Lost());
            Assert.Contains(logLines, l => l.Contains("[RaceExport]") && l.Contains("loss of a standing ship not shared: rec=a ut=50"));
            // Its root went: the owner's game puts it back whole.
            Hit(70, 101);
            Assert.Equal("40: 7002 7003, 60: 7004 7005", Lost());
            Assert.Contains(logLines, l => l.Contains("ut=70") && l.Contains("reason=root-part-lost"));
            // Gone before the last hits.
            Ledger.AddAction(new GameAction { ActionId = "x", Type = GameActionType.VesselEnded, RecordingId = "a", UT = 55 });
            Assert.Equal("40: 7002 7003", Lost());
        }

        [Fact]
        public void TheTypeIsWhatThePlayerSees_OrUnknown()
        {
            AddTree("t1", Flight("a", 10, 20, type: null), Flight("b", 10, 20, type: "Rover", pid: 8), Flight("c", 10, 20, type: "NoSuchType", pid: 9));
            Assert.Equal("a 20- , b 20- Rover, c 20- ", Leftovers());
        }

        [Fact]
        public void OnlySharedFlights_LeaveSomething()
        {
            Recording dirty = Flight("b", 10, 20, pid: 8);
            dirty.FilesDirty = true;
            dirty.FlagEvents.Add(Flag(15));
            AddTree("t1", Flight("a", 10, 20));
            AddTree("t2", dirty);
            Assert.Equal("a 20- Lander", Leftovers());
            Assert.Equal("", Flags());
        }

        // ------------------------------------------------------------------ the flags

        private static FlagEvent Flag(double ut, string site = "Site", double longitude = 20)
        {
            return new FlagEvent
            {
                ut = ut, flagSiteName = site, placedBy = "Bill Kerman", plaqueText = "a\nb", flagURL = "Squad/Flags/default", bodyName = "Mun",
                latitude = 1, longitude = longitude, altitude = 100, rotX = 0.25f, rotY = 0, rotZ = -0.5f, rotW = 1,
            };
        }

        private static void PickUp(Recording rec, double ut, double longitude = 20)
        {
            rec.SegmentEvents.Add(new SegmentEvent { ut = ut, type = SegmentEventType.FlagPickedUp, details = FlagPickUp.FormatDetails("Mun", 1, longitude, 100, "Site") });
        }

        private static void Removed(double ut, string source)
        {
            Assert.True(RemovedReplayFlags.RecordRemoval(new RemovedReplayFlags.Tombstone
            {
                BodyName = "Mun", BodyRadius = 200000, Latitude = 1, Longitude = 20, Altitude = 100, RemovedUT = ut, FlagName = "Site", Source = source,
            }));
        }

        [Fact]
        public void AFlag_IsSharedAsItWasPlanted()
        {
            Recording a = Flight("a", 10, 20);
            a.FlagEvents.Add(Flag(15));
            AddTree("t1", a);
            StandingFlag flag = Assert.Single(Snapshot().Flags);
            Assert.Equal("a Site Bill Kerman a\nb Squad/Flags/default Mun 1 20 100 0.25 0 -0.5 1 15 ", string.Join(" ", new object[] { flag.RecordingId, flag.SiteName,
                flag.PlacedBy, flag.Plaque, flag.FlagUrl, flag.BodyName, flag.Latitude, flag.Longitude, flag.Altitude }.Concat(flag.Rotation.Cast<object>())
                .Concat(new object[] { flag.UT, flag.PickupUT }).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))));
        }

        [Fact]
        public void AFlagOfTwoPiecesOfOneFlight_IsSharedOnce_AndOneWithoutAPlaceIsNot()
        {
            Recording a = Flight("a", 10, 20), b = Flight("b", 20, 30);
            FlagEvent lost = Flag(16, "Lost", double.NaN), nowhere = Flag(17, "Nowhere");
            nowhere.bodyName = null;
            a.FlagEvents.AddRange(new[] { Flag(15), lost, nowhere });
            b.FlagEvents.AddRange(new[] { Flag(15), Flag(25, "Second", 21) });
            AddTree("t1", b, a);
            Assert.Equal("a Site 15-, b Second 25-", Flags());
            Assert.Contains(logLines, l => l.Contains("[RaceSync]") && l.Contains("flags not shared, no usable place or date: 2"));
        }

        /// <summary>A kerbal of a later flight takes it: the flight that planted it says until when it stood.</summary>
        [Fact]
        public void APickedUpFlag_HasItsDate_ThatOfTheFirstPickUpAfterItWasPlanted()
        {
            Recording a = Flight("a", 10, 20), b = Flight("b", 50, 60, pid: 8);
            a.FlagEvents.AddRange(new[] { Flag(15), Flag(16, "Far", 40) });
            PickUp(b, 12);
            PickUp(b, 58);
            PickUp(b, 55);
            AddTree("t1", a);
            AddTree("t2", b);
            Assert.Equal("a Site 15-55, a Far 16-", Flags());
            // The note of the same moment, and of one that a rewind has since taken back.
            Removed(54, "picked-up");
            Assert.Equal("a Site 15-55, a Far 16-", Flags());
        }

        [Fact]
        public void AFlagTakenAwayOutsideAFlight_HasItsDate()
        {
            Recording a = Flight("a", 10, 20);
            a.FlagEvents.Add(Flag(15));
            AddTree("t1", a);
            Removed(90, RemovedReplayFlags.SourceRecovered);
            Removed(80, RemovedReplayFlags.SourceTerminated);
            Assert.Equal("a Site 15-80", Flags());
        }

        /// <summary>A flight that is not merged can still be discarded, and is not told until it is shared.</summary>
        [Fact]
        public void AFlagKnockedOver_WaitsForTheFlightThatDidIt()
        {
            Recording a = Flight("a", 10, 20), b = Flight("b", 50, 60, pid: 8);
            a.FlagEvents.Add(Flag(15));
            AddTree("t1", a);
            Removed(55, "destroyed-in-flight");
            var open = new RecordingTree { Id = "t2", TreeName = "Open", RootRecordingId = "b" };
            b.TreeId = "t2";
            open.AddOrReplaceRecording(b);
            PendingTreeSlot.StashPendingTree(open);
            Assert.Equal("a Site 15-", Flags());
            PendingTreeSlot.PopPendingTree();
            Assert.Equal("a Site 15-55", Flags());
        }
    }
}
