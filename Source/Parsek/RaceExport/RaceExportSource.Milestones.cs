using System;
using System.Collections.Generic;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// Every once-ever milestone row that is in effect, on a ladder or not, also one the ledger does not
        /// count because an earlier flight reached it later on: both dates are on record (design 6.1).
        /// </summary>
        private List<PublicMilestone> Milestones(ICollection<RecordingTree> missions)
        {
            return CommittedMilestoneReach.CollectRowsAtOrBefore(EffectiveState.ComputeELS(), double.PositiveInfinity, null,
                CommittedMilestoneReach.IsOnceEverMilestoneRow, out _)
                .ConvertAll(row => OfItsShip(new PublicMilestone
                {
                    MilestoneId = row.MilestoneId,
                    UT = row.UT,
                    RecordingId = row.RecordingId ?? "",
                    NeverShown = row.IsGapTakeoverRow || row.FlightGone,
                    InOrbit = IsDocking(row.MilestoneId) && DockedInOrbit(missions, row.RecordingId, row.UT),
                }));
        }

        /// <summary>Of any body: another ladder may list more of them than <c>standard-1</c> does.</summary>
        private static bool IsDocking(string milestoneId)
        {
            return milestoneId.EndsWith("/Docking", StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the flight's own record has the docked ship in orbit at that moment. Stock's node takes two
        /// vessels coupled anywhere, on the ground too (decompiled <c>KSPAchievements.Docking.OnPartsCoupled</c>).
        /// The recorder begins a new recording for the ship that a docking makes, with stock's situation of it.
        /// </summary>
        internal static bool DockedInOrbit(ICollection<RecordingTree> missions, string recordingId, double ut)
        {
            if (string.IsNullOrEmpty(recordingId))
                return false;
            foreach (RecordingTree tree in missions)
            {
                if (!tree.Recordings.ContainsKey(recordingId))
                    continue;
                foreach (BranchPoint point in tree.BranchPoints)
                {
                    if (point.Type != BranchPointType.Dock || Math.Abs(point.UT - ut) > FlightCover.SlackSeconds)
                        continue;
                    foreach (string child in point.ChildRecordingIds)
                    {
                        Recording docked;
                        if (tree.Recordings.TryGetValue(child, out docked) && BeganInOrbit(docked))
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Two ships that dock while the player flies a third one get a recording without a start situation, and a save is not
        /// given one for this. Its ghost snapshot is the ship at that second, with stock's own word for where it is.
        /// </summary>
        private static bool BeganInOrbit(Recording docked)
        {
            return string.IsNullOrEmpty(docked.StartSituation)
                ? docked.GhostVisualSnapshot?.GetValue("sit") == nameof(Vessel.Situations.ORBITING)
                : docked.StartSituation == LiveVesselSnapshot.HumanizeSituation(Vessel.Situations.ORBITING);
        }
    }
}
