using System.Collections.Generic;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// Every once-ever milestone row that is in effect, on a ladder or not, also one the ledger does not
        /// count because an earlier flight reached it later on: both dates are on record (design 6.1).
        /// </summary>
        private List<PublicMilestone> Milestones()
        {
            return CommittedMilestoneReach.CollectRowsAtOrBefore(EffectiveState.ComputeELS(), double.PositiveInfinity, null,
                CommittedMilestoneReach.IsOnceEverMilestoneRow, out _)
                .ConvertAll(row => OfItsShip(new PublicMilestone
                {
                    MilestoneId = row.MilestoneId,
                    UT = row.UT,
                    RecordingId = row.RecordingId ?? "",
                    NeverShown = row.IsGapTakeoverRow || row.FlightGone,
                }));
        }
    }
}
