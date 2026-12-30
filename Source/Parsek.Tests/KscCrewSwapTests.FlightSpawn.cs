using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Who sits in a ship a flight, the Tracking Station or a chain tip brings back (todo
    /// STAND-IN-FLOWN-SHIP-SEATS-THE-ORIGINAL): the kerbals who flew it, as at the Space Center.
    /// </summary>
    public partial class KscCrewSwapTests
    {
        /// <summary>A recording that ended in a landed ship with this crew snapshot.</summary>
        private static Recording LandedFlight(string id, string vesselName, ConfigNode snapshot)
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12));
            LiveVesselSnapshot.BodyNameResolverForTesting = TestBodyRegistry.ResolveBodyNameByIndex;
            LiveVesselSnapshot.BodyResolverForTesting = TestBodyRegistry.ResolveBodyByName;
            LiveVesselSnapshot.BodyIndexResolverForTesting = TestBodyRegistry.ResolveBodyIndex;
            snapshot.AddValue("name", vesselName);
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", "10");
            snapshot.AddValue("lon", "20");
            snapshot.AddValue("alt", "70");
            return new Recording
            {
                RecordingId = id,
                VesselName = vesselName,
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                EndpointPhase = RecordingEndpointPhase.TerminalPosition,
                EndpointBodyName = "Kerbin",
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin", latitude = 10, longitude = 20, altitude = 70
                }
            };
        }

        private static List<string> CrewOfSpawnCopy(Recording rec, string context)
        {
            ConfigNode copy = VesselSpawner.BuildValidatedRespawnSnapshot(rec, 1340.0, context);
            Assert.NotNull(copy);
            return CrewReservationManager.ExtractCrewFromSnapshot(copy);
        }

        private static void ResetBodies()
        {
            LiveVesselSnapshot.BodyNameResolverForTesting = null;
            LiveVesselSnapshot.BodyResolverForTesting = null;
            LiveVesselSnapshot.BodyIndexResolverForTesting = null;
            TestBodyRegistry.Reset();
        }

        // Lane EVA-24, both halves: B's end, which the stand-in flew, then A's, the owner's own.
        // catches: Jeb seated in B, and then "already aboard" when his own flight ends.
        [Fact]
        public void FlightSpawn_ASeatAStandInFlew_GoesToThatStandIn_AndTheOwnersFlightKeepsItsOwner()
        {
            try
            {
                CrewReservationManager.SetReplacement(Jeb, Mitcal);
                Recording b = LandedFlight("b", "B", AsRecorded(Ship(new[] { Bill, Mitcal }), Jeb, Mitcal));
                Recording a = LandedFlight("a", "A", Ship(new[] { Jeb }));

                List<string> aboardB = CrewOfSpawnCopy(b, "recording #10 (B)");
                ConfigNode copyOfA = VesselSpawner.BuildValidatedRespawnSnapshot(a, 1500.0, "recording #9 (A)");
                int emptied = VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(
                    copyOfA, aboardB.ToDictionary(name => name, name => "\"B\" (pid=77)"));

                Assert.Equal(new[] { Bill, Mitcal }, aboardB);
                Assert.Equal(0, emptied);
                Assert.Equal(new[] { Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(copyOfA));
                Assert.Contains(logLines, l => l.Contains("[Spawner]")
                    && l.Contains("Crew seats for recording #10 (B) (B): the crew who flew it: Bill Kerman, Mitcal Kerman (standIns=1)"));
                Assert.Contains(logLines, l => l.Contains("Crew seats for recording #9 (A) (A): the crew who flew it: Jebediah Kerman (standIns=0)"));
            }
            finally { ResetBodies(); }
        }

        // The committed recording is never rewritten, and a spawn that failed once is tried again
        // from it. catches: the seats given in the stored snapshot, where the second attempt would
        // give the owner's own seat away too.
        [Fact]
        public void FlightSpawn_OwnerAboardToo_EveryAttemptSeatsTheSame_AndTheRecordingIsUntouched()
        {
            try
            {
                Recording rec = LandedFlight("r", "Rescue", AsRecorded(Ship(new[] { Mitcal, Jeb }), Jeb, Mitcal));
                string stored = rec.VesselSnapshot.ToString();

                Assert.Equal(new[] { Mitcal, Jeb }, CrewOfSpawnCopy(rec, "attempt 1"));
                Assert.Equal(new[] { Mitcal, Jeb }, CrewOfSpawnCopy(rec, "attempt 2"));

                Assert.Equal(stored, rec.VesselSnapshot.ToString());
            }
            finally { ResetBodies(); }
        }

        // The mirror: Jeb himself flew. catches: today's stand-in taking a seat he never had.
        [Fact]
        public void FlightSpawn_TheOwnerFlew_HeComesBack()
        {
            try
            {
                CrewReservationManager.SetReplacement(Jeb, Mitcal);
                Assert.Equal(new[] { Jeb, Bill }, CrewOfSpawnCopy(LandedFlight("a", "A", Ship(new[] { Jeb, Bill })), "a"));
            }
            finally { ResetBodies(); }
        }

        // The stand-in's own EVA, recorded from a ship or started outside.
        [Theory]
        [InlineData(null)]
        [InlineData(Mitcal)]
        public void FlightSpawn_AStandInsEva_IsHisOwn(string evaCrewName)
        {
            try
            {
                ConfigNode eva = Ship(new[] { Mitcal });
                eva.GetNode("PART").SetValue("name", "kerbalEVA");
                Recording rec = LandedFlight("eva", Mitcal, AsRecorded(eva, Jeb, Mitcal));
                rec.EvaCrewName = evaCrewName;

                ConfigNode copy = VesselSpawner.BuildValidatedRespawnSnapshot(rec, 1340.0, "eva");

                Assert.Equal(new[] { Mitcal }, CrewReservationManager.ExtractCrewFromSnapshot(copy));
                Assert.False(VesselSpawner.TryRefuseCrewlessEvaSpawn(copy, rec, "RespawnVessel"));
            }
            finally { ResetBodies(); }
        }

        // A copy handed on to a second reader stays as it is.
        [Fact]
        public void SeatStandInsWhoFlew_Twice_ChangesNothingMore()
        {
            ConfigNode copy = AsRecorded(Ship(new[] { Mitcal, Jeb }), Jeb, Mitcal);

            Assert.Equal(1, KerbalsModule.SeatStandInsWhoFlew(copy, "test"));
            Assert.Equal(0, KerbalsModule.SeatStandInsWhoFlew(copy, "test"));

            Assert.Equal(new[] { Mitcal, Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(copy));
            Assert.Null(copy.GetNode(KerbalsModule.SeatedStandInNodeName));
        }

        // The dead-crew guard judges the kerbals who come back, not the name in the seat.
        // catches: a living stand-in's ship given up because his owner died later, and a dead
        // stand-in's ship brought back empty.
        [Theory]
        [InlineData(Jeb, false)]
        [InlineData(Mitcal, true)]
        public void TheDeadCrewGuard_ReadsWhoFlew(string dead, bool abandoned)
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            SetField(roster[dead], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);
            ConfigNode Flown() => AsRecorded(Ship(new[] { Mitcal }), Jeb, Mitcal);
            var leaf = new Recording { RecordingId = "leaf", VesselName = "B", VesselSnapshot = Flown() };
            var tip = new Recording { RecordingId = "tip", VesselName = "B", VesselSnapshot = Flown() };
            string stored = leaf.VesselSnapshot.ToString();

            Assert.Equal(abandoned, VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(leaf, 10));
            Assert.Equal(abandoned, VesselSpawner.TryAbandonChainTipForDeadCrew(tip, tip.VesselSnapshot, "chain tip"));

            Assert.Equal(abandoned, leaf.SpawnAbandoned);
            Assert.Equal(abandoned, tip.SpawnAbandoned);
            Assert.Equal(stored, leaf.VesselSnapshot.ToString());
        }

        // The mirror: no seat record, so the kerbal named in the seat is the one who counts.
        [Fact]
        public void TheDeadCrewGuard_AShipTheOwnerFlew_IsGivenUpWhenHeIsDead()
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            SetField(roster[Jeb], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);
            var rec = new Recording { RecordingId = "a", VesselName = "A", VesselSnapshot = Ship(new[] { Jeb }) };
            Assert.True(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(rec, 9));
        }

        // catches: a base given up for good because its only crew died in the cabin another flight broke off.
        [Fact]
        public void TheDeadCrewGuard_DoesNotCountTheCrewOfAPartLostLater()
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            SetField(roster[Jeb], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("root", "0");
            ship.AddNode("PART").AddValue("uid", "11");
            ConfigNode cabin = ship.AddNode("PART");
            cabin.AddValue("uid", "12");
            cabin.AddValue("crew", Jeb);
            foreach (ConfigNode part in ship.GetNodes("PART")) part.AddValue("parent", "0");
            var rec = new Recording
            {
                RecordingId = "base", VesselName = "Base", VesselSnapshot = ship,
                ExplicitStartUT = 0.0, ExplicitEndUT = 100.0, TerminalStateValue = TerminalState.Landed,
            };
            Ledger.AddAction(new GameAction
            {
                UT = 150.0, Type = GameActionType.VesselDamaged, RecordingId = "lander",
                LostRecordingId = "base", LostPartUids = new List<uint> { 12u },
            });

            Assert.False(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(rec, 3));
            Assert.False(rec.SpawnAbandoned);

            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            Assert.True(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(rec, 3));
        }

        // The chain tip makes its own copy in a method that needs a running game.
        [Fact]
        public void Wiring_TheChainTipSpawn_SeatsItsCopyBeforeTheDeadCrewGuard()
        {
            string source = SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "VesselGhoster.cs"))).Replace("\r", "");
            int body = source.IndexOf("private uint SpawnChainTipWithResolvedState(", StringComparison.Ordinal);
            int copy = source.IndexOf("ConfigNode spawnSnapshot = vesselSnapshot.CreateCopy();", body, StringComparison.Ordinal);
            int seats = source.IndexOf("VesselSpawner.SeatRecordedCrew(spawnSnapshot, ", copy, StringComparison.Ordinal);
            int guard = source.IndexOf("VesselSpawner.TryAbandonChainTipForDeadCrew(tipRecording, spawnSnapshot, ", copy, StringComparison.Ordinal);
            Assert.True(body > 0 && copy > body && seats > copy && guard > seats,
                $"body={body} copy={copy} seats={seats} guard={guard}");
        }

        // A live ship a stand-in flies is removed for a chain tip that then does not spawn (todo
        // PUT-BACK-SHIP-SEATS-THE-OWNER). catches: Jeb put back in Mitcal's seat.
        [Fact]
        public void PutBack_AfterAFailedChainTipSpawn_TheStandInKeepsHisSeat()
        {
            List<string> aboard = null;
            ChainTipStaleVessel.RestoreOverrideForTesting = (snapshot, pid, scene) =>
            {
                aboard = CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
                return pid;
            };
            try
            {
                var replacement = new StaleVesselReplacement { RemovedName = "Station", Scene = "SPACECENTER" };
                replacement.Removed.Add(new RemovedStaleVessel
                {
                    Pid = 777,
                    Snapshot = AsRecorded(Ship(new[] { Bill, Mitcal }), Jeb, Mitcal)
                });

                Assert.True(ChainTipStaleVessel.CompleteReplacement(new Recording { RecordingId = "tip" }, replacement));

                Assert.Equal(new[] { Bill, Mitcal }, aboard);
            }
            finally { ChainTipStaleVessel.ResetForTesting(); }
        }

        private sealed class UnremovableShip : IClaimedVesselRemovalTarget
        {
            public uint PersistentId => 777;
            public string VesselName => "Station";
            public List<string> DetachCrew() => throw new InvalidOperationException("no removal");
            public void Destroy() { }
            public bool ReleaseCrew(string name) => false;
            public int ReattachCrew() => 0;
        }

        // The mirror in a flight: the claimed ship's removal throws and it is put back.
        [Fact]
        public void PutBack_AfterAFailedDespawn_TheStandInKeepsHisSeat()
        {
            VesselGhoster.ResolveClaimedVesselForTesting = pid => new VesselGhoster.ClaimedVesselForGhosting
            {
                Name = "Station",
                Snapshot = AsRecorded(Ship(new[] { Bill, Mitcal }), Jeb, Mitcal),
                Target = new UnremovableShip()
            };
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => false);
            try
            {
                Assert.False(new VesselGhoster().GhostVessel(777));

                Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                    && l.Contains("the crew who flew it: Bill Kerman, Mitcal Kerman (standIns=1)"));
            }
            finally
            {
                VesselGhoster.ResolveClaimedVesselForTesting = null;
                VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
            }
        }
    }
}
