using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // Which flights turn their arrival at a real station round the target (OrbitArrivalTurn.StationArrival.cs).
    public partial class LandingTurnTests
    {
        private const double StationLapSeconds = 3000.0;

        /// <summary>The transfer member, then a piece in the target's orbit that ends docked.</summary>
        private static List<Recording> LineToAStation()
        {
            Line line = EligibleLine();
            line.Tm.TrackSections.Add(RelativeWithShadow(1400.0, 1500.0, "station", true));
            return new List<Recording> { line.Tm };
        }

        private static OrbitArrivalTurn.StationArrivalInputs AtStation(List<Recording> members, params Recording[] riders)
        {
            var i = Inputs(new Line { Tm = members[0] }, members, riders.ToList());
            i.MemberIndices = Enumerable.Range(0, members.Count).ToArray();
            i.HoldAlignPeriodSeconds = StationLapSeconds;
            i.HasStation = true;
            i.IsBesideItsStation = s => s.anchorRecordingId == "station";
            return new OrbitArrivalTurn.StationArrivalInputs
            {
                Unit = i, HoldIsForTheStation = true, LapSeconds = StationLapSeconds, MissShare = 0.01,
                Touched = new HashSet<string> { "Kerbin" }, FlownUntilUT = 1500.0,
            };
        }

        private static string Decide(in OrbitArrivalTurn.StationArrivalInputs s)
            => OrbitArrivalTurn.DecideStationArrival(s, new OrbitArrivalTurn.LandingRiderOutcome());

        private delegate void Spoil(ref OrbitArrivalTurn.StationArrivalInputs s);

        [Fact]
        public void AnArrivalAtAStation_Turns_AndEachThingInItsWaySaysSo()
        {
            Assert.Null(Decide(AtStation(LineToAStation())));

            void Declines(string reason, Spoil spoil)
            {
                OrbitArrivalTurn.StationArrivalInputs s = AtStation(LineToAStation());
                spoil(ref s);
                Assert.Equal(reason, Decide(s));
            }
            Declines(OrbitArrivalTurn.ReasonNoTransferMember, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.TransferMember = null);
            Declines(OrbitArrivalTurn.ReasonNotHeliocentric, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.CommonAncestor = "Kerbin");
            Declines(OrbitArrivalTurn.ReasonSolarPark, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.DepartedFromHeliocentricPark = true);
            Declines(OrbitArrivalTurn.ReasonLoopAnchor, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.Members[0].LoopAnchorVesselId = 42u);
            Declines(OrbitArrivalTurn.ReasonNoStationHold, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.HoldIsForTheStation = false);
            Declines(OrbitArrivalTurn.ReasonNoStationHold, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.LapSeconds = 2000.0);
            Declines(OrbitArrivalTurn.ReasonDescentTrigger, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.DescentTriggerEngaged = true);
            Declines(OrbitArrivalTurn.ReasonNoRoom, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.CadenceSeconds = s.Unit.CompressedSpanSeconds + 10.0);
            Declines(OrbitArrivalTurn.ReasonTouchesTarget, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Touched.Add("Duna"));
            Declines(OrbitArrivalTurn.ReasonTouchesTarget, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Touched = null);
            Declines(OrbitArrivalTurn.ReasonStationOffTheTurn, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.MissShare = 0.06);
            Declines(OrbitArrivalTurn.ReasonStationOffTheTurn, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.MissShare = double.NaN);
            Declines(OrbitArrivalTurn.ReasonMoonPass, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.ConstrainedMoonCount = 1);
            // Beside another vessel than the station.
            Declines(OrbitArrivalTurn.ReasonRelativeSection, (ref OrbitArrivalTurn.StationArrivalInputs s) => s.Unit.IsBesideItsStation = sec => false);
        }

        // catches: a supply route that ends at the dock losing its timing to a stage the ship dropped later on, at a moon.
        [Fact]
        public void AStageDroppedAfterTheFlownPart_DoesNotStopTheTurn()
        {
            Recording stage = OrbitStage();
            stage.LoopSyncParentIdx = 99;
            var s = AtStation(LineToAStation(), stage);
            Assert.StartsWith(OrbitArrivalTurn.ReasonDebrisUnlinked, Decide(s));
            s.FlownUntilUT = 1150.0;
            Assert.Null(Decide(s));
        }
    }
}
