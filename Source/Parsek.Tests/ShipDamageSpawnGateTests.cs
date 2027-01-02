using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1 (recorder design 12.9.6): after a rewind to before a ship's own end, its end spawn waits
    /// for the last hit another flight does to it. A ghost stands there until then, and every scene
    /// asks for the spawn again after it.
    /// </summary>
    [Collection("Sequential")]
    public class ShipDamageSpawnGateTests : IDisposable
    {
        private const double EndUT = 200, HitUT = 1000, LastHitUT = 5000;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();
        private readonly ChainPauseCoastTests.StandingWorld world = new ChainPauseCoastTests.StandingWorld();
        private double ut;

        public ShipDamageSpawnGateTests()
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
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            RewindContext.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
        }

        private static ConfigNode Snapshot(TerminalState ending)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "P1");
            snapshot.AddValue("sit", ending == TerminalState.Orbiting ? "ORBITING" : "LANDED");
            snapshot.AddValue("type", "Base");
            return snapshot;
        }

        private static void Hit(double at)
        {
            Ledger.AddAction(new GameAction
            {
                UT = at, Type = GameActionType.VesselDamaged, RecordingId = "lander", LostRecordingId = "first",
                LostPartUids = new List<uint> { 7u },
            });
        }

        /// <summary>A ship whose flight ended at 200, hit at 1000 and at 5000.</summary>
        private static Recording DamagedLater(TerminalState ending = TerminalState.Landed)
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, EndUT, ending);
            rec.VesselSnapshot = Snapshot(ending);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Hit(LastHitUT);
            Hit(HitUT);
            return rec;
        }

        private static (bool needsSpawn, string reason) EndSpawn(Recording rec, double at)
            => GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, null, false, nowUT: at);

        // ---------- the gate ----------

        [Theory]
        [InlineData(200.0, false)]
        [InlineData(1000.0, false)]
        [InlineData(4999.9, false)]
        [InlineData(5000.0, true)]
        [InlineData(9000.0, true)]
        public void TheEndSpawn_WaitsForTheLastHit(double at, bool spawns)
        {
            Recording rec = DamagedLater();
            (bool needsSpawn, string reason) = EndSpawn(rec, at);
            Assert.Equal(spawns, needsSpawn);
            Assert.Equal(spawns ? "" : GhostPlaybackLogic.DamagedLaterSpawnReason, reason);
            Assert.Equal(spawns, GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, at).needsSpawn);
            Assert.Equal(!spawns, GhostPlaybackLogic.WaitsPastItsEnd(rec, at));
        }

        // "Is it ever put back?" (no clock), and the gate the stale-copy pass reads as "never".
        [Fact]
        public void ADamagedShip_IsStillAShipThatComesBack()
        {
            Recording rec = DamagedLater();
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, null, false).needsSpawn);
            Assert.True(GhostPlaybackLogic.WaitsPastItsEnd(rec));
            string source = FarWatchMunFixTests.Read("Ghost/GhostPlaybackLogic.SpawnDecision.cs");
            int gate = source.IndexOf("if (TryRejectSpawnBeforeDamage(", StringComparison.Ordinal);
            Assert.True(gate > source.IndexOf("if (TryRejectSpawnForTerminalAndSituation(", StringComparison.Ordinal));
            Assert.Equal(gate, source.LastIndexOf("if (TryRejectSpawnBeforeDamage(", StringComparison.Ordinal));
        }

        [Fact]
        public void AShipNobodyHits_SpawnsAtItsEnd()
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, EndUT, TerminalState.Landed);
            rec.VesselSnapshot = Snapshot(TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.True(EndSpawn(rec, EndUT).needsSpawn);
            Hit(150);
            Hit(EndUT);
            Assert.True(EndSpawn(rec, EndUT).needsSpawn); // the hits its own flight already shows
            Assert.False(GhostPlaybackLogic.WaitsPastItsEnd(rec));
        }

        [Theory]
        [InlineData(GameActionType.VesselRecovered, 3000.0)]
        [InlineData(GameActionType.VesselTerminated, 8000.0)]
        [InlineData(GameActionType.VesselDestroyed, 8000.0)]
        public void AShipThatLeavesTheWorld_NeverSpawns_AndWaitsUntilThatDay(GameActionType row, double gone)
        {
            Recording rec = DamagedLater();
            Ledger.AddAction(new GameAction
            {
                UT = gone, Type = row, RecordingId = row == GameActionType.VesselDestroyed ? "lander" : "first",
                LostRecordingId = row == GameActionType.VesselDestroyed ? "first" : null,
            });
            Assert.True(double.IsNaN(GhostPlaybackLogic.DamagedLaterAtUT(rec)));
            Assert.Equal(gone, GhostPlaybackLogic.RemovedLaterAtUT(rec));
            foreach (double at in new[] { EndUT, LastHitUT, 9000 })
                Assert.False(EndSpawn(rec, at).needsSpawn);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALaterFlightOfTheShip_OwnsItsEnd_AndTheDamageIsNotAsked(bool linked)
        {
            LandedShipBetweenFlightsTests.TwoFlights(linked, TerminalState.Landed, out Recording first, out _);
            first.VesselSnapshot = Snapshot(TerminalState.Landed);
            Hit(HitUT);
            Assert.True(double.IsNaN(GhostPlaybackLogic.DamagedLaterAtUT(first)));
            Assert.False(EndSpawn(first, 6000).needsSpawn);
        }

        // ---------- Real Spawn Control ----------

        // catches: the row of a ship another flight hits reading Later with a greyed Warp, though its date is known
        // (todo WARP-TO-REAL-LEFTOVERS), or its Warp going to the recording's end, where nothing spawns.
        [Theory]
        [InlineData(150.0, true)]
        [InlineData(300.0, true)]
        [InlineData(4999.0, true)]
        [InlineData(5000.0, false)]
        public void ItsWarpToReal_GoesToTheLastHit(double now, bool offered)
        {
            Recording rec = DamagedLater(TerminalState.Orbiting);
            Assert.Equal(LastHitUT, GhostPlaybackLogic.BecomesRealAtUT(rec));
            Assert.Equal(offered, GhostPlaybackLogic.IsNearbySpawnCandidateEligible(rec, now, null));
        }

        [Fact]
        public void TheWarpToReal_OfAShipNobodyHits_GoesToItsEnd()
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, EndUT, TerminalState.Landed);
            rec.VesselSnapshot = Snapshot(TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.Equal(EndUT, GhostPlaybackLogic.BecomesRealAtUT(rec));
            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(rec, 199, null));
            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(rec, EndUT, null));
        }

        // catches: one place of the warp left on the recording's end while the others go to the hit.
        [Fact]
        public void EveryStepOfTheWarp_ReadsTheSameDate()
        {
            foreach (string file in new[]
                     { "Controllers/TimeJumpManager.Placement.cs", "Controllers/ParsekFlightSpawnHost.NearbyScan.cs" })
            {
                string source = FarWatchMunFixTests.Read(file);
                Assert.DoesNotContain("Preview(currentUT, rec.EndUT)", source);
                Assert.DoesNotContain("t1 = rec.EndUT", source);
                Assert.DoesNotContain("TryResolveReadyEnd(rec, rec.EndUT", source);
                Assert.DoesNotContain("rec.EndUT > currentUT", source);
                Assert.Contains("GhostPlaybackLogic.BecomesRealAtUT(rec)", source);
            }
            // A moon can bend the orbit between the ship's end and the hit: the orbit it becomes real on is asked
            // for that moment, and only the wait before it is on the orbit of its end.
            string departure = FarWatchMunFixTests.Read("Controllers/TimeJumpManager.Departure.cs");
            Assert.Contains("GetReadyEndEstimateForScan(target, realAtUT)", departure);
            Assert.Contains("GetReadyEndEstimateForScan(rec, rec.EndUT)", departure);
            string host = FarWatchMunFixTests.Read("Controllers/ParsekFlightSpawnHost.cs");
            int warp = host.IndexOf("void WarpToRecordingEnd(int recordingIndex, string drawnKey)", StringComparison.Ordinal);
            int date = host.IndexOf("double targetUT = ", warp, StringComparison.Ordinal);
            Assert.StartsWith("double targetUT = GhostPlaybackLogic.BecomesRealAtUT(rec);", host.Substring(date));
        }

        // ---------- the Space Center ----------

        [Fact]
        public void AtTheSpaceCenter_TheWaitIsAskedBeforeTheAttemptIsUsedUp()
        {
            Recording rec = DamagedLater();
            Assert.True(ParsekKSC.WaitsForDamageAtKsc(0, rec, HitUT));
            Assert.False(ParsekKSC.WaitsForDamageAtKsc(0, rec, LastHitUT));
            Assert.Contains(logLines, l => l.Contains("[KSCSpawn]") && l.Contains("Spawn held for #0 \"P1\" id=first UT=1000.0")
                && l.Contains(GhostPlaybackLogic.DamagedLaterSpawnReason));

            string source = FarWatchMunFixTests.Read("Controllers/ParsekKSC.cs");
            int body = source.IndexOf("void TrySpawnAtRecordingEnd(", StringComparison.Ordinal);
            int wait = source.IndexOf("&& WaitsForDamageAtKsc(", body, StringComparison.Ordinal);
            int latch = source.IndexOf("TakeEndSpawnTurn(rec, kscSpawnAttempted)", body, StringComparison.Ordinal);
            Assert.True(body > 0 && wait > body && latch > wait);
        }

        // ---------- flight ----------

        private GhostPlaybackEngine NewScene(Recording rec, bool ghost, out ParsekPlaybackPolicy policy)
        {
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                ResolvePlaybackDistanceOverride = (i, traj, state, at) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, at) => world.Distance,
                SetStandingGhostVisibleOverrideForTesting = (state, visible) => { calls.Add("shown=" + visible); return true; },
            };
            policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => -1, calls, () => false);
            policy.CoastDistanceOverrideForTesting = (coast, at) => world.Distance;
            policy.SpawnVesselOrChainTipOverrideForTesting = (r, i) => { calls.Add("spawn"); r.VesselSpawned = true; };
            if (ghost)
                engine.ghostStates[0] = new GhostPlaybackState
                {
                    vesselName = rec.VesselName, ghost = ChainPauseCoastTests.FakeLoadedGhost(),
                };
            return engine;
        }

        /// <summary>One frame of the flight scene: the slot completes when it has not yet, with the live spawn answer.</summary>
        private void Frame(GhostPlaybackEngine engine, ParsekPlaybackPolicy policy, Recording rec, double at)
        {
            ut = at;
            engine.RunPastEndFrameTailForTesting(0, rec, new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId, needsSpawn = EndSpawn(rec, at).needsSpawn, chainEndUT = rec.EndUT,
            }, at, queueCompletion: !engine.HasPastEndCompletionFired(0));
            policy.UpdateContinuationCoasts();
        }

        [Fact]
        public void InFlight_AGhostStandsUntilTheLastHit_ThenTheShipSpawnsOnce()
        {
            Recording rec = DamagedLater();
            GhostPlaybackEngine engine = NewScene(rec, true, out ParsekPlaybackPolicy policy);

            foreach (double at in new[] { 200.5, 999, 1001, 4999 })
            {
                Frame(engine, policy, rec, at);
                Assert.True(engine.HasGhost(0));
            }
            Assert.DoesNotContain("spawn", calls);
            Assert.Contains(logLines, l => l.Contains("until the ship is recovered or gone (put back damaged then): #0")
                && l.Contains("until=5000.0"));

            for (int frame = 0; frame < 5; frame++)
                Frame(engine, policy, rec, LastHitUT + frame);

            Assert.Single(calls.Where(c => c == "spawn"));
            Assert.False(engine.HasGhost(0));
            Assert.Empty(policy.continuationCoasts);
            Assert.True(engine.HasPastEndCompletionFired(0)); // not taken back a second time
        }

        // With its replay hidden no ghost waits, so nothing but the policy brings the completion back.
        [Fact]
        public void InFlight_WithNoGhostToWait_TheShipSpawnsAtTheHitAllTheSame()
        {
            Recording rec = DamagedLater();
            rec.PlaybackEnabled = false;
            GhostPlaybackEngine engine = NewScene(rec, false, out ParsekPlaybackPolicy policy);

            foreach (double at in new[] { 300.0, 1001, 4999 })
                Frame(engine, policy, rec, at);
            Assert.Empty(policy.continuationCoasts);
            Assert.DoesNotContain("spawn", calls);
            Assert.Single(logLines.Where(l => l.Contains("End spawn waits for the hit: #0") && l.Contains("hitUT=5000.0")));

            for (int frame = 0; frame < 5; frame++)
                Frame(engine, policy, rec, LastHitUT + frame);

            Assert.Single(calls.Where(c => c == "spawn"));
            Assert.Single(logLines.Where(l => l.Contains("The wait for the hit is over") && l.Contains("reopened=True")));
        }

        // The map vessel waits for the real ship; one whose ship leaves the world waits for nothing.
        [Fact]
        public void OnTheMap_TheDamagedShipsVesselWaitsForTheRealOne()
        {
            Recording rec = DamagedLater(TerminalState.Orbiting);
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(rec, false));
            Ledger.AddAction(new GameAction { UT = 8000, Type = GameActionType.VesselRecovered, RecordingId = "first" });
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(rec, false));
        }

        // The Tracking Station asks again on every pass, with its clock.
        [Fact]
        public void SourceGate_EveryScenesEndSpawnPassesItsClock()
        {
            Assert.Contains("nowUT: currentUT", FarWatchMunFixTests.Read("Ghost/GhostMapPresence.TrackingStationLifecycle.cs"));
            Assert.Contains("nowUT: currentUT", FarWatchMunFixTests.Read("Controllers/ParsekFlightPlaybackHost.cs"));
        }
    }
}
