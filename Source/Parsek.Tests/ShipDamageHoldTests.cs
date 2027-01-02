using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1 (recorder design 12.9.6): a rewind save that holds the real ship from before another
    /// flight's hit. The ship is held back until its last hit and put back without the lost parts,
    /// once; an older whole copy in a save from after the hit loses them on the spot.
    /// </summary>
    [Collection("Sequential")]
    public class ShipDamageHoldTests : IDisposable
    {
        private const string ShipRec = "rec-rover", HitterRec = "rec-lander";
        private const uint ShipPid = 5151u, PutBackPid = 4242u, HitterPid = 77u;
        private const string ShipGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string PutBackGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const string HitterGuid = "11111111111111111111111111111111";
        private const double EndUT = 200.0, RewindUT = 300.0, HitUT = 500.0, LastHitUT = 700.0;
        private const uint Tank = SnapshotPartRemovalTests.TankUid, Drill = SnapshotPartRemovalTests.DrillUid;
        private const int Whole = SnapshotPartRemovalTests.RoverParts;

        private readonly List<string> logLines = new List<string>();

        public ShipDamageHoldTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            RewindContext.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
        }

        // ---------- the story ----------

        private static Recording Flight(string id, uint pid, string guid, double start, double end)
        {
            return new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = pid, RecordedVesselGuid = guid,
                ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = TerminalState.Landed,
                VesselSnapshot = SnapshotPartRemovalTests.Rover(), PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = end, bodyName = "Kerbin" },
                },
            };
        }

        /// <summary>The rover's flight, over at 200, and the flight that hits it.</summary>
        private static Recording Commit()
        {
            Recording ship = Flight(ShipRec, ShipPid, ShipGuid, 100, EndUT);
            RecordingStore.AddRecordingWithTreeForTesting(ship);
            RecordingStore.AddRecordingWithTreeForTesting(Flight(HitterRec, HitterPid, HitterGuid, 400, 800));
            return ship;
        }

        private static GameAction Row(GameActionType type, double ut, params uint[] lost)
        {
            return new GameAction
            {
                UT = ut, Type = type, RecordingId = HitterRec, LostRecordingId = ShipRec,
                RecoveredVesselPid = ShipPid, LostVesselGuid = ShipGuid,
                LostPartUids = lost.Length > 0 ? new List<uint>(lost) : null,
            };
        }

        private static void Hit(double ut, params uint[] lost)
            => Ledger.AddAction(Row(GameActionType.VesselDamaged, ut, lost));

        private static List<ReFlyHoldEntry> HoldsAfterRewindTo(double cutoffUT, uint pid = ShipPid, string guid = ShipGuid)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)> { (pid, guid, new List<string>()) };
            return ParsekScenario.ScanCommittedFutureUses(
                world, null, null, RecordingStore.CommittedTrees, null,
                EffectiveState.ComputeERS(), EffectiveState.ComputeELS(), null, cutoffUT,
                null, null, out _).FutureEntries;
        }

        private static void Hold(ReFlyHoldEntry entry)
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = entry, VesselName = "Mining Rover RC", Snapshot = SnapshotPartRemovalTests.Rover(),
                },
            }, "test");
        }

        private static (bool needsSpawn, string reason) EndSpawn(Recording rec, double ut)
            => GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, null, false, nowUT: ut);

        /// <summary>The release pass as ParsekScenario wires it, with the spawn itself faked.</summary>
        private static int Release(double ut, uint spawnedPid, List<ConfigNode> putBack,
            List<(uint pid, string guid)> world = null)
        {
            return RewindVesselHold.RunRescuePodReleasePass(ut, false, EffectiveState.ComputeELS(),
                world ?? new List<(uint pid, string guid)>(), null,
                (hold, leftOut) => { putBack.Add(ParsekScenario.BuildReleasedCopy(hold, ut)); return spawnedPid; },
                null, hold => ParsekScenario.DamagedShipOf(hold) != null,
                (hold, pid) => ParsekScenario.NoteHeldShipStands(hold, pid, ut));
        }

        private static int Parts(ConfigNode ship) => ship.GetNodes("PART").Length;

        // ---------- a Re-Fly start ----------

        [Theory]
        [InlineData(null, true)]
        [InlineData(HitterRec, false)] // the replaced flight's own hit: the attempt can hit it again or miss it
        [InlineData(ShipRec, false)]   // the ship's own flight is replaced
        public void AReFlyStart_HoldsAShipAKeptFlightHitsLater(string replaced, bool held)
        {
            Commit();
            Hit(HitUT, Tank);
            var world = new List<(uint pid, string guid, IList<string> crew)> { (ShipPid, ShipGuid, null) };

            List<ReFlyInvokeHold.ChangeClaim> claims = RewindInvoker.CollectPutBackClaims(
                world, EffectiveState.ComputeELS(), RewindUT, id => id == replaced,
                RecordingStore.FindRecordingById, out int rescues, out int hits);
            List<ReFlyHoldEntry> entries = ReFlyInvokeHold.Classify(
                new List<(uint pid, string guid)> { (ShipPid, ShipGuid) }, null,
                RecordingStore.CommittedRecordings, Ledger.Actions, claims, RewindUT, out _);

            Assert.Equal(0, rescues);
            Assert.Equal(held ? 1 : 0, hits);
            if (!held)
            {
                Assert.Empty(entries);
                return;
            }
            Hold(Assert.Single(entries));
            var putBack = new List<ConfigNode>();
            Release(HitUT - 1, ShipPid, putBack);
            Assert.Empty(putBack);
            Release(HitUT, ShipPid, putBack);
            Assert.True(Parts(Assert.Single(putBack)) < Whole);
            Assert.Empty(RewindVesselHold.Holds);
        }

        [Theory]
        [InlineData(null, 1)]
        [InlineData(HitterRec, 0)]
        public void AReFlyStart_HoldsAWreckAKeptFlightPicksAKerbalUpFrom(string replaced, int expected)
        {
            Commit();
            Ledger.AddAction(new GameAction
            {
                UT = HitUT, Type = GameActionType.KerbalRescue, RecordingId = HitterRec, KerbalName = "Rayvan Kerman",
            });
            var world = new List<(uint pid, string guid, IList<string> crew)>
                { (PutBackPid, PutBackGuid, new List<string> { "Rayvan Kerman" }), (ShipPid, ShipGuid, null) };

            List<ReFlyInvokeHold.ChangeClaim> claims = RewindInvoker.CollectPutBackClaims(
                world, EffectiveState.ComputeELS(), RewindUT, id => id == replaced,
                RecordingStore.FindRecordingById, out int rescues, out int hits);
            List<ReFlyHoldEntry> entries = ReFlyInvokeHold.Classify(
                world.Select(v => (v.pid, v.guid)).ToList(), null,
                RecordingStore.CommittedRecordings, Ledger.Actions, claims, RewindUT, out _);

            Assert.Equal(expected, rescues);
            Assert.Equal(0, hits);
            Assert.Equal(expected, entries.Count);
            if (expected == 0) return;
            Assert.Equal(PutBackPid, entries[0].Pid);
            Assert.Equal(HitUT, entries[0].FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entries[0].Evidence);
        }

        // ---------- the claim ----------

        [Fact]
        public void OfTwoHits_TheLastEndsTheHold()
        {
            Recording ship = Commit();
            Hit(LastHitUT, Drill);
            Hit(HitUT, Tank);

            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(RewindUT));

            Assert.Equal(LastHitUT, entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entry.Evidence);
            Assert.Equal(ShipRec, entry.RecordingId);
            Assert.Empty(entry.FlyingRecordingIds);
            Hold(entry);
            Assert.True(RewindVesselHold.HoldsDamagedShipOf(ship));
            Assert.Contains(logLines, l => l.Contains("Damaged ships ahead of the cutoff: claims=2 skipped=0"));
        }

        [Fact]
        public void ARewindToAfterTheLastHit_HoldsNothing()
        {
            Commit();
            Hit(HitUT, Tank);
            Assert.Empty(HoldsAfterRewindTo(HitUT));
        }

        // A hit of a flight that is no longer on the timeline did not happen.
        [Fact]
        public void AHitOfAFlightThatIsGone_HoldsNothing()
        {
            RecordingStore.AddRecordingWithTreeForTesting(Flight(ShipRec, ShipPid, ShipGuid, 100, EndUT));
            Hit(HitUT, Tank);
            Assert.Empty(HoldsAfterRewindTo(RewindUT));
        }

        // The save can hold the ship as Parsek put it back once, under its own pid and launch.
        [Fact]
        public void AShipPutBackBefore_IsHeldUnderItsOwnIds_AndIsStillThisRecordings()
        {
            Recording ship = Commit();
            VesselNameStore.AddLink(PutBackGuid, ShipGuid, VesselIdentityLinkKind.Spawn, "test");
            Hit(HitUT, Tank);

            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(RewindUT, PutBackPid, PutBackGuid));

            Assert.Equal(PutBackPid, entry.Pid);
            Hold(entry);
            Assert.True(RewindVesselHold.HoldsDamagedShipOf(ship));
            Assert.Contains(logLines, l => l.Contains("Damaged ship found by its recording: rec=rec-rover")
                && l.Contains("heldPid=4242"));
        }

        [Theory]
        [InlineData(GameActionType.VesselDestroyed, ReFlyInvokeHold.EvidenceTerminated)]
        [InlineData(GameActionType.VesselTerminated, ReFlyInvokeHold.EvidenceTerminated)]
        [InlineData(GameActionType.VesselRecovered, ReFlyInvokeHold.EvidenceRecovery)]
        public void AShipThatIsGoneLater_IsHeldForThat_NotForItsDamage(GameActionType gone, string evidence)
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            GameAction row = Row(gone, LastHitUT);
            if (gone != GameActionType.VesselDestroyed)
            {
                row.RecordingId = ShipRec;
                row.LostRecordingId = null;
            }
            Ledger.AddAction(row);

            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(RewindUT));

            Assert.Equal(evidence, entry.Evidence);
            Assert.Equal(LastHitUT, entry.FirstClaimUT);
            Hold(entry);
            Assert.False(RewindVesselHold.HoldsDamagedShipOf(ship));
            Assert.Contains(logLines, l => l.Contains("Damage claim ignored: pid=5151") && l.Contains("evidence=" + evidence));
        }

        // The later flight's own ghost and end spawn carry the ship, also when the hit comes first.
        [Theory]
        [InlineData(400.0)]
        [InlineData(600.0)]
        public void ALaterFlightOfTheShip_Wins(double startUT)
        {
            Recording ship = Commit();
            RecordingStore.AddRecordingWithTreeForTesting(Flight("rec-later", ShipPid, ShipGuid, startUT, 900));
            Hit(HitUT, Tank);

            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(RewindUT));

            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, entry.Evidence);
            Assert.Equal(startUT, entry.FirstClaimUT);
            Hold(entry);
            Assert.False(RewindVesselHold.HoldsDamagedShipOf(ship));
        }

        private static List<ReFlyHoldEntry> Classify(params ReFlyInvokeHold.ChangeClaim[] claims)
            => ReFlyInvokeHold.Classify(new List<(uint pid, string guid)> { (ShipPid, ShipGuid) }, null,
                new List<Recording>(), new List<GameAction>(), claims, RewindUT, out _);

        private static ReFlyInvokeHold.ChangeClaim Claim(double ut, string kind, string recordingId)
            => new ReFlyInvokeHold.ChangeClaim
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, UT = ut, Kind = kind, RecordingId = recordingId,
            };

        [Theory]
        [InlineData(400.0)]
        [InlineData(600.0)]
        public void ALaterDock_Wins(double dockUT)
        {
            ReFlyHoldEntry entry = Assert.Single(Classify(
                Claim(HitUT, ReFlyInvokeHold.ClaimKindDamage, ShipRec), Claim(dockUT, null, "rec-tug")));
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, entry.Evidence);
            Assert.Equal(dockUT, entry.FirstClaimUT);
            Assert.Equal("rec-tug", entry.RecordingId);
        }

        // A stranded kerbal is picked up from the ship and it is hit too: it comes back once, after both.
        [Theory]
        [InlineData(400.0, 500.0)]
        [InlineData(600.0, 600.0)]
        public void WithARescueToo_TheShipComesBackAfterBoth_AsTheDamagedOne(double pickupUT, double until)
        {
            ReFlyHoldEntry entry = Assert.Single(Classify(
                Claim(pickupUT, ReFlyInvokeHold.ClaimKindRescue, "rec-rescue"),
                Claim(HitUT, ReFlyInvokeHold.ClaimKindDamage, ShipRec)));
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entry.Evidence);
            Assert.Equal(until, entry.FirstClaimUT);
            Assert.Equal(ShipRec, entry.RecordingId);
        }

        // A ghost chain's tip brings the ship back itself; an earlier rescue still decides as before.
        [Theory]
        [InlineData(true, RewindVesselHold.EvidenceChain, 600.0)]
        [InlineData(false, ReFlyInvokeHold.EvidenceRescue, 500.0)]
        public void AChainHold_WinsOverEarlierDamage(bool damage, string evidence, double until)
        {
            var chain = new ReFlyHoldEntry
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = 600, RecordingId = "rec-tip",
                Evidence = RewindVesselHold.EvidenceChain,
            };
            var other = new ReFlyHoldEntry
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = HitUT, RecordingId = ShipRec,
                Evidence = ReFlyInvokeHold.EvidenceRescue, LaterDamage = damage,
            };
            ReFlyHoldEntry merged = Assert.Single(RewindVesselHold.Merge(
                new List<ReFlyHoldEntry> { chain }, new List<ReFlyHoldEntry> { other }));
            Assert.Equal(evidence, merged.Evidence);
            Assert.Equal(until, merged.FirstClaimUT);
        }

        // ---------- the put-back ----------

        [Fact]
        public void TheRelease_TakesOutWhatWasLostByThen_AndKeepsTheHeldCopyWhole()
        {
            Commit();
            Hit(HitUT, Drill);
            Hit(LastHitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            RewindVesselHold.Hold hold = RewindVesselHold.Holds[0];

            Assert.Equal(Whole - 1, Parts(ParsekScenario.BuildReleasedCopy(hold, HitUT)));
            Assert.Equal(Whole, Parts(ParsekScenario.BuildReleasedCopy(hold, HitUT - 1)));

            var putBack = new List<ConfigNode>();
            Assert.Equal(0, Release(LastHitUT - 0.1, ShipPid, putBack));
            Assert.Empty(putBack);
            Assert.Equal(1, Release(LastHitUT, ShipPid, putBack));

            Assert.Equal(Whole - 10, Parts(Assert.Single(putBack)));
            Assert.Equal(Whole, Parts(hold.Snapshot));
            Assert.Empty(RewindVesselHold.Holds);
            Assert.Contains(logLines, l => l.Contains("Held ship stripped of its lost parts: 'Mining Rover RC' pid=5151")
                && l.Contains("removed=10 of=27"));
            Assert.Contains(logLines, l => l.Contains("Damaged ship put back after the hit: 'Mining Rover RC' pid=5151")
                && l.Contains("hitUT=700.0"));
            Assert.DoesNotContain(logLines, l => l.Contains("empty derelict"));
        }

        [Fact]
        public void PartsThatCannotBeTakenOut_BringTheWholeShipBack_WithAWarning()
        {
            Commit();
            Hit(HitUT, SnapshotPartRemovalTests.RootUid);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));

            var putBack = new List<ConfigNode>();
            Assert.Equal(1, Release(HitUT, ShipPid, putBack));

            Assert.Equal(Whole, Parts(Assert.Single(putBack)));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Held ship is put back whole")
                && l.Contains("reason=root-part-lost"));
        }

        // The hold and the end spawn come due at the same moment: one of them brings the ship, and
        // the recording knows it even when the ship stands there under another pid.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NeverTwoShips_AtTheHit(bool putBackBefore)
        {
            Recording ship = Commit();
            VesselNameStore.AddLink(PutBackGuid, ShipGuid, VesselIdentityLinkKind.Spawn, "test");
            Hit(HitUT, Tank);
            uint heldPid = putBackBefore ? PutBackPid : ShipPid;
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT, heldPid, putBackBefore ? PutBackGuid : ShipGuid)));

            foreach (double ut in new[] { EndUT, HitUT - 1, HitUT, HitUT + 100 })
                Assert.Equal((false, GhostPlaybackLogic.HeldForDamageSpawnReason), EndSpawn(ship, ut));

            Assert.Equal(1, Release(HitUT, heldPid, new List<ConfigNode>()));

            Assert.True(ship.VesselSpawned);
            Assert.Equal(heldPid, ship.SpawnedVesselPersistentId);
            Assert.False(EndSpawn(ship, HitUT).needsSpawn);
            Assert.Contains(logLines, l => l.Contains("Damaged ship stands, its recording's end spawn is settled: rec=rec-rover"));
        }

        // A kerbal was picked up from the ship, it was hit, and a tug docks to it later and is lost with it. At the
        // hit the hold becomes the tug's: the ship stays out of the world, so its end spawn may not bring it either.
        [Fact]
        public void HeldOnForALaterDock_TheEndSpawnDoesNotBringTheShip()
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            Hold(new ReFlyHoldEntry
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = HitUT, RecordingId = ShipRec,
                Evidence = ReFlyInvokeHold.EvidenceRescue, LaterDamage = true,
            });
            int spawns = 0;
            RewindVesselHold.RunRescuePodReleasePass(HitUT, false, null, new List<(uint pid, string guid)>(), null,
                (hold, leftOut) => { spawns++; return ShipPid; }, null, hold => true, null, null,
                hold => new ReFlyHoldEntry
                {
                    Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = 600, RecordingId = "rec-tug",
                    Evidence = ReFlyInvokeHold.EvidenceChanges,
                });

            Assert.Equal(0, spawns);
            Assert.Equal("rec-tug", Assert.Single(RewindVesselHold.Holds).Entry.RecordingId);
            foreach (double ut in new[] { HitUT, HitUT + 50, 700 })
                Assert.Equal((false, GhostPlaybackLogic.HeldForDamageSpawnReason), EndSpawn(ship, ut));

            // Another launch of the same craft, or no hit at all: such a hold says nothing about this end spawn.
            RewindVesselHold.Holds[0].Entry.LaunchGuid = PutBackGuid;
            Assert.True(EndSpawn(ship, 700).needsSpawn);
            RewindVesselHold.Holds[0].Entry.LaunchGuid = ShipGuid;
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            Assert.True(EndSpawn(ship, 700).needsSpawn);
        }

        // The rewind holds the ship for its own flight, which brings it to where it is hit after that. That hold
        // stays in the list when its flight is over, and keeps no end spawn off.
        [Fact]
        public void FlownFirstAndHitLater_ComesBackAtTheHit()
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(50));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, entry.Evidence);
            Hold(entry);

            Assert.Equal(0, Release(HitUT, ShipPid, new List<ConfigNode>()));
            Assert.Single(RewindVesselHold.Holds);
            Assert.False(EndSpawn(ship, HitUT - 1).needsSpawn);
            Assert.True(EndSpawn(ship, HitUT).needsSpawn);
        }

        // A Re-Fly start keeps the copy of a live ship, which names the owner in a seat his stand-in sits in.
        [Fact]
        public void AReFlyStartsHold_BringsTheStandInBack_NotTheKerbalHeStandsInFor()
        {
            ConfigNode live = SnapshotPartRemovalTests.Rover();
            live.GetNodes("PART")[0].AddValue("crew", "Leia Kerman");
            KerbalsModule.ReverseMapCrewNamesInSnapshot(
                live, new Dictionary<string, string> { ["Bob Kerman"] = "Leia Kerman" }, "test");
            Assert.Contains("Bob Kerman", live.GetNodes("PART")[0].GetValues("crew"));

            Assert.True(RewindVesselHold.KeepShipTakenFromTheWorld(new ReFlyHoldEntry
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = HitUT, RecordingId = ShipRec,
                Evidence = ReFlyInvokeHold.EvidenceRescue, LaterDamage = true,
            }, "Mining Rover RC", live, RewindUT, "test", VesselSpawner.SeatWhoFlewInAHold));
            var putBack = new List<ConfigNode>();
            Assert.Equal(1, Release(HitUT, ShipPid, putBack));

            Assert.Contains("Leia Kerman", putBack[0].GetNodes("PART")[0].GetValues("crew"));
            Assert.DoesNotContain("Bob Kerman", putBack[0].GetNodes("PART")[0].GetValues("crew"));
            Assert.Contains("Bob Kerman", live.GetNodes("PART")[0].GetValues("crew"));
        }

        // From the moment the hold is gone only the recording's claim keeps its end spawn off.
        [Fact]
        public void TheRecordingKnowsItsShip_BeforeTheHoldGoes()
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            int asked = 0;
            RewindVesselHold.RunRescuePodReleasePass(HitUT, false, null, new List<(uint pid, string guid)>(), null,
                (hold, leftOut) => ShipPid, null, hold => true, (hold, pid) =>
                {
                    asked++;
                    Assert.Single(RewindVesselHold.Holds);
                    ParsekScenario.NoteHeldShipStands(hold, pid, HitUT);
                });
            Assert.Equal(1, asked);
            Assert.Empty(RewindVesselHold.Holds);
            Assert.False(EndSpawn(ship, HitUT).needsSpawn);
        }

        [Fact]
        public void AShipTheLoadedWorldAlreadyHolds_IsNotPutBackAgain_ByEither()
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            var putBack = new List<ConfigNode>();

            Assert.Equal(0, Release(HitUT, ShipPid, putBack, new List<(uint pid, string guid)> { (ShipPid, ShipGuid) }));

            Assert.Empty(putBack);
            Assert.Empty(RewindVesselHold.Holds);
            Assert.False(EndSpawn(ship, HitUT).needsSpawn);
            Assert.Contains(logLines, l => l.Contains("Damaged ship release skipped: 'Mining Rover RC' pid=5151"));
        }

        // A failed put-back leaves the ship to the recording's own end spawn.
        [Fact]
        public void AFailedRelease_IsTriedAgain_AndTheEndSpawnStaysOut()
        {
            Recording ship = Commit();
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            Assert.Equal(0, Release(HitUT, 0u, new List<ConfigNode>()));
            Assert.Equal((false, GhostPlaybackLogic.HeldForDamageSpawnReason), EndSpawn(ship, HitUT));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Damaged ship could not be put back, its hold stays"));
            Assert.Equal(1, Release(HitUT + 5, ShipPid, new List<ConfigNode>()));
            Assert.Empty(RewindVesselHold.Holds);
            Assert.False(EndSpawn(ship, HitUT + 5).needsSpawn);
        }

        // The rescued kerbal's pod keeps its own words and never touches a recording's spawn claim.
        [Fact]
        public void AnotherRescuesHold_IsNotThisShips()
        {
            Commit();
            Recording hitter = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == HitterRec);
            Hold(new ReFlyHoldEntry
            {
                Pid = ShipPid, LaunchGuid = ShipGuid, FirstClaimUT = HitUT, RecordingId = HitterRec,
                Evidence = ReFlyInvokeHold.EvidenceRescue,
            });
            Assert.False(RewindVesselHold.HoldsDamagedShipOf(hitter));
            Assert.Equal(1, Release(HitUT, ShipPid, new List<ConfigNode>()));
            Assert.False(hitter.VesselSpawned);
            Assert.Contains(logLines, l => l.Contains("Rescue pod released as its empty derelict"));
        }

        // Another flight docked to the rover and left it, then it was hit: the hit has a row for each of the
        // two flights that flew it, and the later one brings the rover back at its end.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AShipTwoFlightsFlew_ComesBackOnce(bool laterFlightsRowFirst)
        {
            Commit();
            const string LaterRec = "rec-rover-after-the-tug";
            Recording later = Flight(LaterRec, ShipPid, ShipGuid, 220, 280);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            VesselNameStore.AddLink(PutBackGuid, ShipGuid, VesselIdentityLinkKind.Spawn, "test");
            GameAction first = Row(GameActionType.VesselDamaged, HitUT, Tank);
            GameAction second = Row(GameActionType.VesselDamaged, HitUT, Tank);
            (laterFlightsRowFirst ? first : second).LostRecordingId = LaterRec;
            Ledger.AddAction(first);
            Ledger.AddAction(second);

            ReFlyHoldEntry entry = Assert.Single(HoldsAfterRewindTo(RewindUT, PutBackPid, PutBackGuid));
            Assert.Equal(LaterRec, entry.RecordingId);
            Hold(entry);
            Assert.Equal((false, GhostPlaybackLogic.HeldForDamageSpawnReason), EndSpawn(later, HitUT));

            var putBack = new List<ConfigNode>();
            Assert.Equal(1, Release(HitUT, PutBackPid, putBack));

            Assert.True(Parts(Assert.Single(putBack)) < Whole);
            Assert.Equal(PutBackPid, later.SpawnedVesselPersistentId);
            Assert.False(EndSpawn(later, HitUT).needsSpawn);
        }

        // ---------- a hold carried over a load ----------

        // Two rewinds in a row, the second to before the rover's own flight: a hold kept then would show
        // the rover where that flight leaves it before it has flown.
        [Theory]
        [InlineData(50.0, true, 0)]
        [InlineData(RewindUT, true, 1)]
        [InlineData(150.0, false, 1)]
        public void ACarriedHold_EndsWhereTheShipsOwnFlightReplays(double landingUT, bool replays, int kept)
        {
            Commit();
            VesselNameStore.AddLink(PutBackGuid, ShipGuid, VesselIdentityLinkKind.Spawn, "test");
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT, PutBackPid, PutBackGuid)));

            List<RewindVesselHold.Hold> left = RewindVesselHold.DropDamageHoldsTheirFlightBringsBack(
                RewindVesselHold.Holds, landingUT, ParsekScenario.DamagedShipOf, rec => replays);

            Assert.Equal(kept, left.Count);
            Assert.Equal(kept == 0, logLines.Any(l => l.Contains("Carried hold of a damaged ship dropped: 'Mining Rover RC' pid=4242")));
        }

        [Fact]
        public void AHoldOlderThanAHit_IsHeldOnUntilThatHit_NeverLess()
        {
            Commit();
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            ParsekScenario.ExtendDamageHoldsToTheLastHit();
            Assert.Equal(HitUT, RewindVesselHold.Holds[0].Entry.FirstClaimUT);

            Hit(LastHitUT, Drill);
            ParsekScenario.ExtendDamageHoldsToTheLastHit();

            Assert.Equal(LastHitUT, RewindVesselHold.Holds[0].Entry.FirstClaimUT);
            Assert.Single(logLines.Where(l => l.Contains("Damaged ship held on to a later hit:")));
        }

        [Fact]
        public void ACarriedHold_TakesTheDateOfItsShipsLastHit()
        {
            Commit();
            Hit(HitUT, Tank);
            Hold(Assert.Single(HoldsAfterRewindTo(RewindUT)));
            Hit(LastHitUT, Drill);

            RewindVesselHold.RefreshCarriedDates(RewindVesselHold.Holds, HoldsAfterRewindTo(RewindUT));

            Assert.Equal(LastHitUT, RewindVesselHold.Holds[0].Entry.FirstClaimUT);
        }

        // ---------- an older whole copy in the restored save ----------

        private const double LandingUT = 1000.0;

        private static RewindSpawnScope.RewindSaveInventory Inventory(params string[] known)
        {
            var inventory = new RewindSpawnScope.RewindSaveInventory { HasParsekScenario = true };
            foreach (string id in known) inventory.KnownRecordingIds.Add(id);
            return inventory;
        }

        private static List<RewindSpawnScope.StaleDamage> Stale(RewindSpawnScope.RewindSaveInventory inventory,
            double landingUT = LandingUT, string inactive = null, string exemptTree = null, uint excluded = 0u,
            uint pid = ShipPid, string guid = ShipGuid)
        {
            return RewindSpawnScope.ResolveStaleDamage(
                new List<(uint pid, string guid)> { (pid, guid), (HitterPid, HitterGuid), (9u, null) },
                Ledger.Actions, RecordingStore.CommittedRecordings, landingUT, inventory,
                inactive == null ? null : new[] { inactive }, null, exemptTree,
                excluded == 0u ? null : new HashSet<uint> { excluded }, "test");
        }

        [Fact]
        public void AnOlderCopy_LosesThePartsOfBothHits_OnlyOnce()
        {
            Commit();
            Hit(HitUT, Tank);
            Hit(LastHitUT, Drill);

            RewindSpawnScope.StaleDamage hit = Assert.Single(Stale(Inventory(ShipRec)));

            Assert.Equal(ShipPid, hit.Pid);
            Assert.Equal(ShipRec, hit.RecordingId);
            Assert.Equal(LastHitUT, hit.LastHitUT);
            Assert.Equal(new[] { Drill, Tank }.OrderBy(u => u), hit.LostPartUids.OrderBy(u => u));

            ConfigNode whole = SnapshotPartRemovalTests.Rover();
            ConfigNode once = RewindSpawnScope.StripStaleDamage(whole, hit, null, "test", out int removed);
            Assert.Equal(10, removed);
            Assert.Equal(Whole - 10, Parts(once));
            Assert.Equal(Whole, Parts(whole));

            ConfigNode twice = RewindSpawnScope.StripStaleDamage(once, hit, null, "test", out removed);
            Assert.Equal(0, removed);
            Assert.Equal(once.ToString(), twice.ToString());
            Assert.Contains(logLines, l => l.Contains("lacks the lost parts already"));
        }

        [Fact]
        public void AnOlderCopyParsekPutBack_IsFoundByItsLink_AndItsPartsByTheirFirstIds()
        {
            Commit();
            VesselNameStore.AddLink(PutBackGuid, ShipGuid, VesselIdentityLinkKind.Spawn, "test");
            Hit(HitUT, 900001u);

            RewindSpawnScope.StaleDamage hit = Assert.Single(
                Stale(Inventory(ShipRec), pid: PutBackPid, guid: PutBackGuid));

            Assert.Equal(PutBackPid, hit.Pid);
            RewindSpawnScope.StripStaleDamage(SnapshotPartRemovalTests.Rover(), hit,
                uid => uid == Drill ? 900001u : uid, "test", out int removed);
            Assert.Equal(1, removed);
        }

        [Fact]
        public void OnlyAHitTheSaveCannotKnow_ByAFlightOfTheTimeline_CountsForAnOlderCopy()
        {
            Commit();
            Hit(HitUT, Tank);
            Assert.Single(Stale(Inventory(ShipRec), landingUT: HitUT));
            Assert.Empty(Stale(Inventory(ShipRec), landingUT: HitUT - 1)); // the hold's
            Assert.Empty(Stale(Inventory(ShipRec, HitterRec)));
            Assert.Empty(Stale(Inventory(), inactive: HitterRec));
            Assert.Empty(Stale(Inventory(), inactive: ShipRec));
            Assert.Empty(Stale(Inventory(), excluded: ShipPid));
            Assert.Empty(Stale(Inventory(),
                exemptTree: RecordingStore.CommittedRecordings.Single(r => r.RecordingId == HitterRec).TreeId));
            Assert.Empty(Stale(null));
        }

        [Fact]
        public void AnOlderCopyThatCannotBeStripped_StaysWhole_WithAWarning()
        {
            var hit = new RewindSpawnScope.StaleDamage { Pid = ShipPid, Guid = ShipGuid, RecordingId = ShipRec, LastHitUT = HitUT };
            hit.LostPartUids.Add(SnapshotPartRemovalTests.RootUid);
            ConfigNode copy = RewindSpawnScope.StripStaleDamage(
                SnapshotPartRemovalTests.Rover(), hit, null, "test", out int removed);
            Assert.Equal(0, removed);
            Assert.Equal(Whole, Parts(copy));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("stays whole"));
        }

        // ---------- the live wiring ----------

        [Fact]
        public void SourceGate_TheScenarioWiresThePasses()
        {
            string source = FarWatchMunFixTests.Read("Controllers/ParsekScenario.RewindVesselHold.cs");
            Assert.Contains("place.PutInto(BuildReleasedCopy(hold, currentUT)), leftOut, preserveIdentity: true)", source);
            Assert.Contains("hold => DamagedShipOf(hold) != null,", source);
            Assert.Contains("(hold, pid) => NoteHeldShipStands(hold, pid, currentUT),", source);
            Assert.Contains("+ ApplyStaleDamage(", source);
            Assert.Contains("ExtendDamageHoldsToTheLastHit()",
                FarWatchMunFixTests.Read("Controllers/ParsekFlightPlaybackHost.cs"));
        }
    }
}
