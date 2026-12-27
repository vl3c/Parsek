using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A mission trimmed to start at an undock: the ship and the station it leaves start at the same moment, and the
    /// ship is the one the loop is about.</summary>
    [Collection("Sequential")]
    public class FirstShipTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> said = new List<string>();

        public FirstShipTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static GhostPlaybackLogic.LoopUnit FromTheUndock(LoopFlight f, double undockUT)
        {
            GhostPlaybackLogic.LoopUnit unit = f.Loop(m => m.SpanStartFloorUT = undockUT).Unit;
            Assert.Null(f.Refusal);
            Assert.Equal(undockUT, unit.SpanStartUT, 3);
            Assert.Equal(2, unit.MemberIndices.Count(i => Math.Abs(unit.MemberStartUT(i, 0.0) - unit.SpanStartUT) < 1e-6));
            return unit;
        }

        // catches: the station, committed first, taken for the ship: a watch goes on with the station when a run of the loop ends.
        [Theory]
        [InlineData("station-direct-recorded", "LSD5 Tug", "Station A")]
        [InlineData("depot-route-recorded", "Transporter", "Depot")]
        public void AMissionThatStartsAtAnUndock_IsTheShips(string fixture, string ship, string station)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            Assert.True(f.Refusal == null, f.Refusal);
            BranchPoint undock = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock
                && b.ChildRecordingIds.Any(id => f.Tree.Recordings[id].VesselName == station)).OrderBy(b => b.UT).First();
            ParsekLog.TestSinkForTesting = said.Add;
            ParsekLog.VerboseOverrideForTesting = true;

            GhostPlaybackLogic.LoopUnit unit = FromTheUndock(f, undock.UT);

            Assert.Equal(ship, f.Committed[unit.OwnerIndex].VesselName);
            Assert.Equal(unit.OwnerIndex, unit.MemberIndices[0]);
            // The station is still flown, and stands before the ship in the list.
            Assert.Equal(station, f.Committed[unit.MemberIndices[1]].VesselName);
            Assert.True(unit.MemberIndices[1] < unit.OwnerIndex);
            Assert.Contains(said, l => l.Contains("[Mission]") && l.Contains("timed by the ship '" + ship + "'") && l.Contains("not by the station '" + station + "'"));
        }
    }
}
