using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G4, item 19 of the design review: after a rewind to before its flight ended, a ship that is recovered,
    /// terminated or destroyed on a later day waits as a ghost from the end of its flight until that day, relays and
    /// is on the flight map, as a ship a later flight takes on does.
    /// </summary>
    [Collection("Sequential")]
    public class ShipRemovedLaterWaitsTests : IDisposable
    {
        private const double RemovedUT = 5000;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();
        private readonly List<int> built = new List<int>();
        private readonly ChainPauseCoastTests.StandingWorld world = new ChainPauseCoastTests.StandingWorld();
        private double ut;

        public ShipRemovedLaterWaitsTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
        }

        private static int IndexOf(Recording rec) => RecordingStore.CommittedRecordings.ToList().IndexOf(rec);

        internal static Recording RemovedLater(TerminalState ending,
            GameActionType row = GameActionType.VesselRecovered, double at = RemovedUT)
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, 200, ending);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Ledger.AddAction(new GameAction
            {
                UT = at, Type = row,
                RecordingId = row == GameActionType.VesselDestroyed ? "lander" : rec.RecordingId,
                LostRecordingId = row == GameActionType.VesselDestroyed ? rec.RecordingId : null,
            });
            return rec;
        }

        private static TrajectoryPlaybackFlags Flags(Recording rec)
            => new TrajectoryPlaybackFlags { recordingId = rec.RecordingId, needsSpawn = false, chainEndUT = rec.EndUT };

        private GhostPlaybackEngine NewScene(out ParsekPlaybackPolicy policy, Func<int> watched = null)
        {
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                ResolvePlaybackDistanceOverride = (i, traj, state, at) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, at) => world.Distance,
                SetStandingGhostVisibleOverrideForTesting = (state, visible) => { calls.Add("shown=" + visible); return true; },
                LoadKeptGhostOverrideForTesting = (i, state) =>
                {
                    built.Add(i);
                    state.ghost = ChainPauseCoastTests.FakeLoadedGhost();
                },
            };
            policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, watched ?? (() => -1), calls, () => false);
            policy.CoastDistanceOverrideForTesting = (coast, at) => world.Distance;
            return engine;
        }

        private void Frame(GhostPlaybackEngine engine, ParsekPlaybackPolicy policy, Recording rec, double at,
            bool completes = false)
        {
            ut = at;
            calls.Clear();
            engine.RunPastEndFrameTailForTesting(IndexOf(rec), rec, Flags(rec), ut, queueCompletion: completes);
            policy.UpdateContinuationCoasts();
        }

        private static void GiveGhost(GhostPlaybackEngine engine, Recording rec)
        {
            engine.ghostStates[IndexOf(rec)] = new GhostPlaybackState
            {
                vesselName = rec.VesselName, ghost = ChainPauseCoastTests.FakeLoadedGhost(),
            };
        }

        [Theory]
        [InlineData(TerminalState.Landed, GameActionType.VesselRecovered)]
        [InlineData(TerminalState.Splashed, GameActionType.VesselRecovered)]
        [InlineData(TerminalState.Landed, GameActionType.VesselTerminated)]
        [InlineData(TerminalState.Landed, GameActionType.VesselDestroyed)]
        [InlineData(TerminalState.Orbiting, GameActionType.VesselRecovered)]
        [InlineData(TerminalState.Orbiting, GameActionType.VesselTerminated)]
        public void Ship_WaitsUntilTheDayItIsGone(TerminalState ending, GameActionType row)
        {
            Recording rec = RemovedLater(ending, row);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            GiveGhost(engine, rec);

            Frame(engine, policy, rec, 200.5, completes: true);
            ContinuationCoast coast = policy.continuationCoasts["first"];
            Assert.Equal(ending != TerminalState.Orbiting, coast.Stands);
            Assert.Equal(RemovedUT, coast.TakeoverUT);
            Assert.True(coast.ShipRemoved);
            Assert.Null(coast.Takeover);
            Assert.Contains(logLines, l => l.Contains("until the ship is recovered or gone")
                && l.Contains("id=first endUT=200.0 until=5000.0") && l.Contains("watched=False"));

            string drawn = ending == TerminalState.Orbiting ? "position:first" : "shown=True";
            foreach (double at in new[] { 201.0, 2000.0, 4999.0 })
            {
                Frame(engine, policy, rec, at);
                Assert.True(engine.HasGhost(IndexOf(rec)), at.ToString(CultureInfo.InvariantCulture));
                Assert.Contains(drawn, calls);
            }

            Frame(engine, policy, rec, RemovedUT);
            Assert.False(engine.HasGhost(IndexOf(rec)));
            Assert.Empty(policy.continuationCoasts);
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:"));
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseShipRemoved: #0"));
        }

        [Theory]
        [InlineData(1000.0, true)]
        [InlineData(5000.0, false)]
        [InlineData(6000.0, false)]
        public void SceneBegunInTheWait_BringsTheShip_AfterTheDayItDoesNot(double at, bool waits)
        {
            Recording rec = RemovedLater(TerminalState.Landed);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            world.Distance = 300;
            Frame(engine, policy, rec, at, completes: true);
            Frame(engine, policy, rec, at + 1);
            Assert.Equal(waits, engine.HasGhost(IndexOf(rec)));
            Assert.Equal(waits ? new[] { IndexOf(rec) } : new int[0], built);
        }

        // One warp step over the end and the day: the ghost that ended does not stay for a frame.
        [Fact]
        public void ClockPastTheDayAtTheEnd_KeepsNothing()
        {
            Recording rec = RemovedLater(TerminalState.Landed);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            GiveGhost(engine, rec);
            Frame(engine, policy, rec, 9000, completes: true);
            Assert.False(engine.HasGhost(IndexOf(rec)));
            Assert.Empty(policy.continuationCoasts);
        }

        // The watch must not hold for months on a ship at rest: it ends as ever, and the ship stays.
        [Fact]
        public void WatchedShip_TheWatchEndsAsEver_AndTheShipStays()
        {
            Recording rec = RemovedLater(TerminalState.Landed);
            int at = IndexOf(rec);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy, () => at);
            GiveGhost(engine, rec);
            Frame(engine, policy, rec, 200.5, completes: true);
            Assert.Single(calls.Where(c => c.StartsWith("endhold:")));
            Assert.True(policy.WaitsForItsRemoval(at));
            Assert.True(engine.HasGhost(at));

            string watch = FarWatchMunFixTests.Read("Controllers/WatchModeController.cs");
            Assert.Contains("held != null && !StaysAfterTheWatch(idx))", watch);
            Assert.Contains("&& !StaysAfterTheWatch(idx))",
                FarWatchMunFixTests.Read("Controllers/WatchModeController.EndCountdown.cs"));
        }

        [Fact]
        public void RemovalTakenBack_LetsTheGhostGo()
        {
            Recording rec = RemovedLater(TerminalState.Landed);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            GiveGhost(engine, rec);
            Frame(engine, policy, rec, 200.5, completes: true);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            Frame(engine, policy, rec, 300);
            Assert.False(engine.HasGhost(IndexOf(rec)));
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverLost"));
        }

        [Theory]
        [InlineData(150.0)]
        [InlineData(200.0)]
        public void RemovedByItsEnd_IsNoWait(double at)
        {
            Recording rec = RemovedLater(TerminalState.Landed, at: at);
            Assert.True(double.IsNaN(GhostPlaybackLogic.RemovedLaterAtUT(rec)));
            Assert.False(GhostPlaybackLogic.WaitsPastItsEnd(rec));
        }

        [Fact]
        public void WaitingShip_IsHeldForRelaying_UntilTheDay()
        {
            Recording rec = RemovedLater(TerminalState.Orbiting);
            var input = new GhostCommNetEligibilityInput
            {
                HasRecordingId = true, HasRenderableData = true, ActivationStartUT = 100, EndUT = 200,
            };
            GhostCommNetMath.ApplyContinuationHold(ref input, rec, RecordingStore.CommittedRecordings, null, false,
                r => false, "FLIGHT", null, null);
            Assert.True(input.HasContinuationHold);
            Assert.Equal(RemovedUT, input.ContinuationHoldUntilUT);
            Assert.Contains(logLines, l => l.Contains("Continuation hold: key=first") && l.Contains("takeover=ship-removed"));
            Assert.True(GhostCommNetMath.EvaluateEligibility(input, 3000).Eligible);
            Assert.False(GhostCommNetMath.EvaluateEligibility(input, 5001).Eligible);
        }

        [Fact]
        public void WaitingShipInOrbit_KeepsItsFlightMapVessel_UntilTheDay_AndNoShipIsExpected()
        {
            Recording rec = RemovedLater(TerminalState.Orbiting);
            rec.VesselSnapshot = rec.VesselSnapshot ?? new ConfigNode("VESSEL");
            bool Holds(double at) => ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                rec, false, false, at, RecordingStore.CommittedRecordings, out _, out _);
            Assert.True(Holds(201));
            Assert.True(Holds(4999));
            Assert.False(Holds(5000));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(rec, false));
        }

        [Theory]
        [InlineData(ContinuationTakeoverKind.None, 0, 5000, ContinuationTakeoverKind.HoldUntil, 5000, true)]
        [InlineData(ContinuationTakeoverKind.HoldUntil, 3000, 5000, ContinuationTakeoverKind.HoldUntil, 3000, false)]
        [InlineData(ContinuationTakeoverKind.HoldUntil, 7000, 5000, ContinuationTakeoverKind.HoldUntil, 5000, true)]
        [InlineData(ContinuationTakeoverKind.CarriedAtEnd, 150, 5000, ContinuationTakeoverKind.CarriedAtEnd, 150, false)]
        [InlineData(ContinuationTakeoverKind.HoldUntil, 3000, double.NaN, ContinuationTakeoverKind.HoldUntil, 3000, false)]
        internal void EndedByRemoval_TheEarlierOfTheTwo(ContinuationTakeoverKind kind, double takeoverUT, double removalUT,
            ContinuationTakeoverKind expected, double until, bool removed)
        {
            ContinuationTakeover result = GhostCommNetMath.EndedByRemoval(
                new ContinuationTakeover { Kind = kind, TakeoverUT = takeoverUT, CarrierIndex = 0 }, removalUT);
            Assert.Equal(expected, result.Kind);
            Assert.Equal(until, result.TakeoverUT);
            Assert.Equal(removed, result.ShipRemoved);
        }

        // Routes: a ship with a removal date never comes back, so a route to it is lost, not held.
        [Fact]
        public void SourceGate_ARouteReadsTheSameRemovalRow()
        {
            Assert.Contains("EffectiveState.EarliestVesselRemovalRowUTLive(end)",
                FarWatchMunFixTests.Read("Rewind/SavedFlightHold.cs"));
        }
    }
}
