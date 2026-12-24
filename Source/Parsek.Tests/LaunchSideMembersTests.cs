using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which members of a looped landing stay on screen while the landing plays
    /// (<see cref="MissionLoopUnitBuilder.SelectLaunchSideMembers"/>), on the committed
    /// <c>duna-park-recorded</c> fixture through the real builder: member 7 is the probe left in
    /// orbit at Kerbin, member 11 the ship that flies to Duna.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchSideMembersTests : IDisposable
    {
        private const int Probe = 7;
        private const int Transfer = 11;

        public LaunchSideMembersTests() => Reset(true);

        public void Dispose() => Reset(false);

        private static void Reset(bool suppress)
        {
            ParsekLog.ResetTestOverrides();
            if (suppress)
                ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = suppress;
            MissionLoopUnitBuilder.SuppressLogging = suppress;
            OptimizerRepeatPassSweepTests.Reset();
        }

        private static OrbitArrivalTurnFixtureTests.LoadedUnit Build(Action<List<Recording>> mutate = null)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u =
                OrbitArrivalTurnFixtureTests.BuildUnit("duna-park-recorded", mutate);
            Assert.True(u.Unit.HasDescentTrigger);
            Assert.Equal(Transfer, u.TransferMemberIndex);
            return u;
        }

        [Fact]
        public void TheProbeLeftAtKerbin_StaysOnScreen_TheShipsThatLeftDoNot()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = Build();
            Assert.True(u.Unit.IsLaunchSideMember(Probe));
            Assert.False(u.Unit.IsLaunchSideMember(Transfer));
            Assert.DoesNotContain(u.Unit.DescentMemberIndices, i => u.Unit.IsLaunchSideMember(i));
        }

        [Fact]
        public void ASecondShipThatAlsoFlewToTheDestination_IsNotLaunchSide()
        {
            // The probe takes the transfer ship's legs: its later row at Duna could be in the descent
            // set, and its earlier one on the raw clock would show it twice.
            OrbitArrivalTurnFixtureTests.LoadedUnit u = Build();
            List<Recording> twoShips = u.Committed.ToList();
            twoShips[Probe].OrbitSegments = new List<OrbitSegment>(twoShips[Transfer].OrbitSegments);
            Assert.DoesNotContain(Probe, Select(u, twoShips));
        }

        [Fact]
        public void AShipWithARowInTheDescentSet_IsNotLaunchSide_WhateverItsOwnDataSays()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = Build();
            List<Recording> sameShip = u.Committed.ToList();
            Assert.Contains(Probe, Select(u, sameShip));
            Recording landing = sameShip[u.Unit.DescentMemberIndices[0]];
            sameShip[Probe].RecordedVesselGuid = landing.RecordedVesselGuid;
            sameShip[Probe].VesselName = landing.VesselName;
            Assert.DoesNotContain(Probe, Select(u, sameShip));
        }

        [Fact]
        public void AUnitWithNoDescentSet_NamesNone()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = Build();
            Assert.Null(MissionLoopUnitBuilder.SelectLaunchSideMembers(
                u.Committed, u.Unit.MemberIndices, null, u.Plan, new OrbitArrivalTurnFixtureTests.RotatingStockBodies()));
        }

        private static int[] Select(OrbitArrivalTurnFixtureTests.LoadedUnit u, List<Recording> committed)
            => MissionLoopUnitBuilder.SelectLaunchSideMembers(
                   committed, u.Unit.MemberIndices, u.Unit.DescentMemberIndices, u.Plan, new OrbitArrivalTurnFixtureTests.RotatingStockBodies())
               ?? new int[0];
    }
}
