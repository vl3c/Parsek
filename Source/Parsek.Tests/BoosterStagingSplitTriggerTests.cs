using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class BoosterStagingSplitTriggerTests
    {
        [Fact]
        public void ResolveDeferredSplitCheckTrigger_JointBreakWinsWhenBothSignalsArePresent()
        {
            var trigger = ParsekFlight.ResolveDeferredSplitCheckTrigger(
                pendingSplitInProgress: false,
                recorderIsRecording: true,
                jointBreakPending: true,
                decoupleCreatedVesselsPending: true);

            Assert.Equal(ParsekFlight.DeferredSplitCheckTrigger.JointBreak, trigger);
        }

        [Fact]
        public void ResolveDeferredSplitCheckTrigger_DecoupleCreatedVesselsStartFallbackCheck()
        {
            var trigger = ParsekFlight.ResolveDeferredSplitCheckTrigger(
                pendingSplitInProgress: false,
                recorderIsRecording: true,
                jointBreakPending: false,
                decoupleCreatedVesselsPending: true);

            Assert.Equal(ParsekFlight.DeferredSplitCheckTrigger.DecoupleCreatedVessel, trigger);
        }

        [Fact]
        public void ResolveDeferredSplitCheckTrigger_SuppressesNewCheckWhileSplitAlreadyPending()
        {
            var trigger = ParsekFlight.ResolveDeferredSplitCheckTrigger(
                pendingSplitInProgress: true,
                recorderIsRecording: true,
                jointBreakPending: true,
                decoupleCreatedVesselsPending: true);

            Assert.Equal(ParsekFlight.DeferredSplitCheckTrigger.None, trigger);
        }

        [Fact]
        public void ResolveDeferredSplitCheckTrigger_DoesNotStartWhenRecorderIsInactive()
        {
            var trigger = ParsekFlight.ResolveDeferredSplitCheckTrigger(
                pendingSplitInProgress: false,
                recorderIsRecording: false,
                jointBreakPending: false,
                decoupleCreatedVesselsPending: true);

            Assert.Equal(ParsekFlight.DeferredSplitCheckTrigger.None, trigger);
        }

        [Fact]
        public void ShouldCaptureDecoupleCreatedVessel_MatchesRecordedVessel()
        {
            bool capture = ParsekFlight.ShouldCaptureDecoupleCreatedVessel(
                recordedVesselPid: 2708531065u,
                originalVesselPid: 2708531065u);

            Assert.True(capture);
        }

        [Fact]
        public void ShouldCaptureDecoupleCreatedVessel_IgnoresUnrelatedVessel()
        {
            bool capture = ParsekFlight.ShouldCaptureDecoupleCreatedVessel(
                recordedVesselPid: 2708531065u,
                originalVesselPid: 3819315892u);

            Assert.False(capture);
        }

        [Fact]
        public void ShouldCaptureDecoupleCreatedVessel_IgnoresMissingRecordedPid()
        {
            bool capture = ParsekFlight.ShouldCaptureDecoupleCreatedVessel(
                recordedVesselPid: 0u,
                originalVesselPid: 2708531065u);

            Assert.False(capture);
        }

        [Fact]
        public void TrySelectDecouplePartOriginSeed_MatchesRootPartPid()
        {
            var expected = new TrajectoryPoint
            {
                ut = 113.34,
                latitude = 12.3,
                longitude = 45.6,
                altitude = 78.9
            };

            bool selected = ParsekFlight.TrySelectDecouplePartOriginSeed(
                2057942744u,
                (uint pid, out TrajectoryPoint point) =>
                {
                    Assert.Equal(2057942744u, pid);
                    point = expected;
                    return true;
                },
                out TrajectoryPoint seed);

            Assert.True(selected);
            Assert.Equal(expected.ut, seed.ut);
            Assert.Equal(expected.latitude, seed.latitude);
            Assert.Equal(expected.longitude, seed.longitude);
            Assert.Equal(expected.altitude, seed.altitude);
        }

        [Fact]
        public void TrySelectDecouplePartOriginSeed_IgnoresMissingRootPartPid()
        {
            bool invoked = false;

            bool selected = ParsekFlight.TrySelectDecouplePartOriginSeed(
                0u,
                (uint pid, out TrajectoryPoint point) =>
                {
                    invoked = true;
                    point = new TrajectoryPoint();
                    return true;
                },
                out _);

            Assert.False(selected);
            Assert.False(invoked);
        }

        [Fact]
        public void TrySelectDecouplePartOriginSeed_FallsBackWhenSeedMissing()
        {
            bool selected = ParsekFlight.TrySelectDecouplePartOriginSeed(
                3027027466u,
                (uint pid, out TrajectoryPoint point) =>
                {
                    Assert.Equal(3027027466u, pid);
                    point = default;
                    return false;
                },
                out _);

            Assert.False(selected);
        }

        [Fact]
        public void ShouldUseUndockPartOriginSeed_OnlyWhenUndockedPartIsRoot()
        {
            Assert.True(ParsekFlight.ShouldUseUndockPartOriginSeed(
                undockedPartPersistentId: 9001u,
                rootPartPersistentId: 9001u));

            Assert.False(ParsekFlight.ShouldUseUndockPartOriginSeed(
                undockedPartPersistentId: 9001u,
                rootPartPersistentId: 9002u));

            Assert.False(ParsekFlight.ShouldUseUndockPartOriginSeed(
                undockedPartPersistentId: 0u,
                rootPartPersistentId: 9001u));

            Assert.False(ParsekFlight.ShouldUseUndockPartOriginSeed(
                undockedPartPersistentId: 9001u,
                rootPartPersistentId: 0u));
        }

        [Fact]
        public void ResolveDeferredSplitBranchUT_PrefersCapturedDecoupleSeedUT()
        {
            var captured = new Dictionary<uint, TrajectoryPoint>
            {
                [1079957709u] = new TrajectoryPoint { ut = 25.38 },
                [1789849836u] = new TrajectoryPoint { ut = 25.39 },
                [999u] = new TrajectoryPoint { ut = 12.00 }
            };

            double branchUT = ParsekFlight.ResolveDeferredSplitBranchUT(
                fallbackUT: 25.40,
                exactTriggerUT: double.NaN,
                newVesselPids: new[] { 1079957709u, 1789849836u },
                capturedTrajectoryPoints: captured);

            Assert.Equal(25.38, branchUT, 3);
        }

        [Fact]
        public void ResolveDeferredSplitBranchUT_UsesExactTriggerUTWhenNoCapturedSeedExists()
        {
            double branchUT = ParsekFlight.ResolveDeferredSplitBranchUT(
                fallbackUT: 41.33,
                exactTriggerUT: 41.25,
                newVesselPids: new[] { 3027027466u, 2130796824u },
                capturedTrajectoryPoints: new Dictionary<uint, TrajectoryPoint>());

            Assert.Equal(41.25, branchUT, 3);
        }

        [Fact]
        public void ResolveDeferredSplitBranchUT_FallsBackToDeferredCheckUTWithoutExactSignals()
        {
            double branchUT = ParsekFlight.ResolveDeferredSplitBranchUT(
                fallbackUT: 61.39,
                exactTriggerUT: double.NaN,
                newVesselPids: new[] { 3271565278u, 633147235u },
                capturedTrajectoryPoints: null);

            Assert.Equal(61.39, branchUT, 3);
        }

        [Fact]
        public void ShouldPreferLiveBreakupChildSeed_ControlledLiveChildResidualBeyondTolerance_ReturnsTrue()
        {
            bool preferLive = ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: true,
                liveVesselAvailable: true,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: 42.0,
                propagatedSeedLiveRootResidualMeters: 270.0,
                toleranceMeters: 50.0);

            Assert.True(preferLive);
        }

        // Half a second at 2.2 km/s: the ship has flown 1118 m on since the seed. Replacing the
        // seed for that left every probe dropped at speed with nothing recorded for its first
        // half second (todo PROBE-FIRST-HALF-SECOND-MISSING).
        [Fact]
        public void ShouldPreferLiveBreakupChildSeed_ShipOnlyFlewOn_KeepsCapturedSeed()
        {
            Assert.False(ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: true,
                liveVesselAvailable: true,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: 1118.66,
                propagatedSeedLiveRootResidualMeters: 0.0,
                toleranceMeters: 50.0));
        }

        [Theory]
        [InlineData(1118.66, true)]
        [InlineData(42.0, false)]
        public void ShouldPreferLiveBreakupChildSeed_NoResidual_TheDistanceDecides(double distance, bool expected)
        {
            Assert.Equal(expected, ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: true,
                liveVesselAvailable: true,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: distance,
                propagatedSeedLiveRootResidualMeters: double.NaN,
                toleranceMeters: 50.0));
        }

        // The seed's world position is read from its latitude and longitude half a second later,
        // so it has turned with the body. Round the Sun that is 100 km.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void BodyFixedSeedResidual_InertialAndGroundRelativeVelocities_BothReachTheShip(bool inertial)
        {
            var start = new Vector3d(1000, 2000, 3000);
            var orbital = new Vector3d(4000, 0, 600);
            var ground = new Vector3d(195000, 0, 20);
            Vector3d surface = orbital - ground;
            const double dt = 0.5;
            // Inertial: the ship moved by the orbital velocity and the seed by the ground's.
            // Ground-relative: the scene turns with the body, so the seed stands still.
            Vector3d ship = start + (inertial ? orbital : surface) * dt;
            Vector3d seed = inertial ? start + ground * dt : start;
            Vector3d v = inertial ? orbital : surface;
            var velocity = new Vector3((float)v.x, (float)v.y, (float)v.z);

            double residual = ParsekFlight.ComputeBodyFixedBreakupSeedResidualMeters(
                seed, velocity, ground, 100.0, ship, 100.0 + dt);
            Assert.True(residual < 0.1, residual.ToString("R", CultureInfo.InvariantCulture));

            double wrongShip = ParsekFlight.ComputeBodyFixedBreakupSeedResidualMeters(
                seed, velocity, ground, 100.0, ship + new Vector3d(0, 270, 0), 100.0 + dt);
            Assert.Equal(270.0, wrongShip, 1);
        }

        [Fact]
        public void BodyFixedSeedResidual_WindowTooLong_ReturnsNaN()
        {
            Assert.True(double.IsNaN(ParsekFlight.ComputeBodyFixedBreakupSeedResidualMeters(
                Vector3d.zero, Vector3.zero, Vector3d.zero, 10.0, Vector3d.zero, 11.5)));
        }

        [Fact]
        public void ShouldPreferLiveBreakupChildSeed_DistanceAndResidualWithinTolerance_KeepsCapturedSeed()
        {
            bool preferLive = ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: true,
                liveVesselAvailable: true,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: 42.0,
                propagatedSeedLiveRootResidualMeters: 42.0,
                toleranceMeters: 50.0);

            Assert.False(preferLive);
        }

        [Fact]
        public void ShouldPreferLiveBreakupChildSeed_DebrisOrMissingLiveVessel_KeepsCapturedSeed()
        {
            Assert.False(ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: false,
                liveVesselAvailable: true,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: 270.0,
                propagatedSeedLiveRootResidualMeters: 270.0,
                toleranceMeters: 50.0));

            Assert.False(ParsekFlight.ShouldPreferLiveBreakupChildSeed(
                childHasController: true,
                liveVesselAvailable: false,
                capturedSeedAvailable: true,
                seedLiveRootDistanceMeters: 270.0,
                propagatedSeedLiveRootResidualMeters: 270.0,
                toleranceMeters: 50.0));
        }

        [Fact]
        public void ComputeBreakupSeedPropagatedResidualMeters_RawTravelMatchesVelocity_ReturnsZeroResidual()
        {
            double residual = ParsekFlight.ComputeBreakupSeedPropagatedResidualMeters(
                seedWorld: new Vector3d(0, 0, 0),
                seedVelocity: new Vector3(1200f, 0f, 1249f),
                seedUT: 154.93,
                liveRootWorld: new Vector3d(600, 0, 624.5),
                liveUT: 155.43);

            Assert.Equal(0.0, residual, 3);
        }

        [Fact]
        public void ComputeBreakupSeedPropagatedResidualMeters_AlongTrackCorrectAltitudeMiss_ReturnsResidual()
        {
            double residual = ParsekFlight.ComputeBreakupSeedPropagatedResidualMeters(
                seedWorld: new Vector3d(0, 0, 0),
                seedVelocity: new Vector3(1200f, 0f, 1249f),
                seedUT: 154.93,
                liveRootWorld: new Vector3d(600, 270, 624.5),
                liveUT: 155.43);

            Assert.Equal(270.0, residual, 3);
        }

        [Fact]
        public void ComputeBreakupSeedPropagatedResidualMeters_BeyondCoalescerWindow_ReturnsNaN()
        {
            double residual = ParsekFlight.ComputeBreakupSeedPropagatedResidualMeters(
                seedWorld: new Vector3d(0, 0, 0),
                seedVelocity: new Vector3(100f, 0f, 0f),
                seedUT: 10.0,
                liveRootWorld: new Vector3d(100, 0, 0),
                liveUT: 11.5);

            Assert.True(double.IsNaN(residual));
        }

        [Fact]
        public void PrepareRecorderStartCollections_NullCaches_CreateFreshCachesAndRequestSubscription()
        {
            List<int> created = null;
            Dictionary<uint, bool> controllerStatus = null;
            Dictionary<uint, string> trajectorySeeds = null;

            bool shouldSubscribe = ParsekFlight.PrepareRecorderStartCollections(
                ref created,
                ref controllerStatus,
                ref trajectorySeeds);

            Assert.True(shouldSubscribe);
            Assert.NotNull(created);
            Assert.NotNull(controllerStatus);
            Assert.NotNull(trajectorySeeds);
            Assert.Empty(created);
            Assert.Empty(controllerStatus);
            Assert.Empty(trajectorySeeds);
        }

        [Fact]
        public void PrepareRecorderStartCollections_ExistingCaches_AreClearedAndReused()
        {
            var created = new List<int> { 1, 2, 3 };
            var controllerStatus = new Dictionary<uint, bool>
            {
                [7u] = true
            };
            var trajectorySeeds = new Dictionary<uint, string>
            {
                [8u] = "seed"
            };

            bool shouldSubscribe = ParsekFlight.PrepareRecorderStartCollections(
                ref created,
                ref controllerStatus,
                ref trajectorySeeds);

            Assert.False(shouldSubscribe);
            Assert.NotNull(created);
            Assert.NotNull(controllerStatus);
            Assert.NotNull(trajectorySeeds);
            Assert.Empty(created);
            Assert.Empty(controllerStatus);
            Assert.Empty(trajectorySeeds);
        }
    }
}
