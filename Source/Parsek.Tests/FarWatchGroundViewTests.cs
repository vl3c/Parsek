using System;
using Xunit;

namespace Parsek.Tests
{
    // todo WATCH-LANDED-GHOST-FAR-FROM-SHIP: stock draws the ground only round the active vessel, so a landed ghost
    // 50 to 170 km from the player's ship stood on the smeared map picture of Minmus.
    public class FarWatchGroundViewTests
    {
        private const double Mu = 1.7658e9, Radius = 60000.0;
        private static readonly Vector3d Spin = new Vector3d(0.0, -2.0 * Math.PI / 40400.0, 0.0);

        // V's flight: miner at 5 m, the depot in a 50 km orbit, 50 to 170 km apart.
        [Theory]
        [InlineData(true, 5.0, 160_000.0, true)]
        [InlineData(true, 5.0, 50_000.0, true)]
        [InlineData(true, 5.0, 39_999.0, false)]       // beside the ship the ground is there
        [InlineData(true, 9_999.0, 60_000.0, true)]
        [InlineData(true, 10_000.0, 60_000.0, false)]
        [InlineData(false, 5.0, 160_000.0, false)]     // another body always takes the far watch
        [InlineData(true, double.NaN, 160_000.0, false)] // no ground at all (Jool, the Sun)
        [InlineData(true, 5.0, double.MaxValue, false)]  // no reading
        [InlineData(true, 5.0, double.NaN, false)]
        public void ALowGhostAwayFromTheShip_NeedsTheGround(bool onShipBody, double height, double distance, bool expected)
        {
            Assert.Equal(expected, FarWatchGroundView.Needs(onShipBody, height, distance));
        }

        // catches: the view going back and forth at one distance.
        [Fact]
        public void TheDroneKeepsALowGhostNearerThanItTakesIt()
        {
            Assert.True(FarWatchGroundView.EnterDistanceMeters - FarWatchDecisions.HandbackDistanceMeters >= 10_000.0);
            Assert.True(FarWatchGroundView.EnterDistanceMeters < FarWatchDecisions.TakeoverDistanceMeters);
        }

        [Fact]
        public void HeightIsOverTheSeaWhereTheGroundIsUnderIt()
        {
            Assert.Equal(100.0, FarWatchGroundView.HeightOverGround(100.0, -900.0, true));
            Assert.Equal(1000.0, FarWatchGroundView.HeightOverGround(100.0, -900.0, false));
            Assert.Equal(5.0, FarWatchGroundView.HeightOverGround(2505.0, 2500.0, false));
        }

        [Fact]
        public void TheTakeover_TakesItWithinTheNearRange_AndOnlyThen()
        {
            Assert.True(FarWatchDecisions.ShouldTakeOver(true, FarWatchState.Idle, 45_000.0, needsGround: true));
            Assert.False(FarWatchDecisions.ShouldTakeOver(true, FarWatchState.Idle, 45_000.0));
            Assert.False(FarWatchDecisions.ShouldTakeOver(true, FarWatchState.Following, 45_000.0, needsGround: true));
            Assert.False(FarWatchDecisions.ShouldTakeOver(false, FarWatchState.Idle, 45_000.0, needsGround: true));
            Assert.False(FarWatchDecisions.ShouldTakeOver(true, FarWatchState.Idle, double.NaN, needsGround: true));
        }

        private static FarWatchWatchRequest Ask(FarWatchState state, bool following, bool startAllowed, double distance = 45_000.0)
            => FarWatchDecisions.DecideWatchRequest(state, following, true, false, true, distance, startAllowed, needsGround: true);

        // catches: a Watch press refused for the ground's sake, and a landed ghost handed back on a W in the far watch.
        [Fact]
        public void Watch_GoesToTheDrone_ElseToTheNearWatchAsBefore()
        {
            Assert.Equal(FarWatchWatchRequest.FarWatchDirect, Ask(FarWatchState.Idle, false, true));
            Assert.Equal(FarWatchWatchRequest.NearWatch, Ask(FarWatchState.Idle, false, false));
            Assert.Equal(FarWatchWatchRequest.FollowInFarWatch, Ask(FarWatchState.Following, true, false));
            Assert.Equal(FarWatchWatchRequest.HandBackThenNearWatch, Ask(FarWatchState.Following, false, false));
            Assert.Equal(FarWatchWatchRequest.RefusedUnsafe, Ask(FarWatchState.Idle, false, false, 51_000.0));
        }

        private static Vector3d At(double radius, double deg)
            => new Vector3d(Math.Cos(deg * Math.PI / 180.0) * radius, 0.0, Math.Sin(deg * Math.PI / 180.0) * radius);

        private static bool ShipPasses(double altitude, double behindDeg, out double closest, double speedFactor = 1.0)
        {
            double m = Radius + altitude, speed = Math.Sqrt(Mu / m) * speedFactor, a = behindDeg * Math.PI / 180.0;
            var vel = new Vector3d(Math.Sin(a) * speed, 0.0, Math.Cos(a) * speed);
            return FarWatchPass.ShipPassesStandingGhost(At(Radius + 5.0, 0.0), At(m, -behindDeg), vel, Spin, Mu, Radius,
                out closest, out _);
        }

        // catches: the view going to the ship and back on every low orbit over the landed ghost.
        [Theory]
        [InlineData(10_000.0)]
        [InlineData(20_000.0)]
        public void AShipInLowOrbitOverIt_OnlyPasses(double altitude)
        {
            Assert.True(ShipPasses(altitude, 15.0, out double closest));
            Assert.InRange(closest, altitude - 50.0, altitude + 2000.0);
        }

        [Fact]
        public void AShipThatComesDownOrVeryNear_DoesNotPass()
        {
            Assert.False(ShipPasses(10_000.0, 15.0, out _, 0.8));
            Assert.False(ShipPasses(4_000.0, 15.0, out _));
            Assert.False(FarWatchPass.ShipPassesStandingGhost(At(Radius, 0.0), At(Radius + 20_000.0, 0.0), Vector3d.zero, Spin,
                Mu, Radius, out _, out _));
        }

        [Fact]
        public void SourceGate_TheFollowTickAsksTheGroundFirst_AndTheNearWatchAsksForIt()
        {
            string tick = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs")),
                "private void TickFollow()");
            int hand = tick.IndexOf("ShouldHandBackForDistance(state, onShipBody, distToShip)", StringComparison.Ordinal);
            int ground = tick.IndexOf("ShipOnlyPassesStandingGhost(", StringComparison.Ordinal);
            int pass = tick.IndexOf("GhostOnlyPassesShip(", StringComparison.Ordinal);
            Assert.True(hand >= 0 && ground > hand && pass > ground);
            string zone = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.GhostPositioner.cs"));
            Assert.Contains("|| GhostNeedsGroundView(recIdx, activeVesselDistance)", zone);
        }

        /// <summary>V, 2027-01-01: W steps through the ships within 50 km of the one you watch.</summary>
        [Fact]
        public void SourceGate_WStepsOnlyToShipsNearTheWatchedOne()
        {
            string code = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            Assert.Contains("return idx == watchedRecordingIndex || IsGhostNearWatchedGhost(idx);",
                FarWatchSource.Body(code, "internal void CycleToNextWatchable()"));
            Assert.Contains("watched.ghost.transform, other.ghost.transform) < WatchEnterCutoffMeters",
                FarWatchSource.Body(code, "private bool IsGhostNearWatchedGhost(int index)"));
        }
    }
}
