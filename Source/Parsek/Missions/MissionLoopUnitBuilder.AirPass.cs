using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // An arrival that brakes in the target's air and goes back to space (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP):
    // the hold at the SOI edge puts the planet under the first pass, and holds for everything after it only
    // while nothing in between is cut.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The arrival hold with the destination loiter whole
        /// (<see cref="RetryPlainHoldKeepingDestinationLoiterWhole"/>) for a unit whose re-timed loiter cut
        /// (<paramref name="destTrim"/>) ends after an air pass that went back to space. False, and the
        /// re-timed cut stands, for every other unit and where the cadence has no room for the whole loiter.
        /// Pure apart from the log.
        /// </summary>
        private static bool KeepLoiterAfterAirPassWhole(
            string missionName, IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            int transferMemberIndex, ConstraintExtraction extraction, ReaimMissionPlan plan,
            in DestinationLoiterTrim.DestinationLoiterTrimResult destTrim,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, double phaseAnchorUT, double spanStartUT, IBodyInfo bodyInfo,
            double effectiveCadence, double span, double launchHoldPeriodSeconds, bool parkingTriggerTimesArrival,
            out ArrivalHoldPlanner.ArrivalHoldResult hold, out IReadOnlyList<GhostPlaybackLogic.LoopCut> cutsUsed)
        {
            hold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            cutsUsed = loiterCuts;
            if (!destTrim.Applied || !destTrim.HasDestinationCut
                || transferMemberIndex < 0 || transferMemberIndex >= committed.Count)
                return false;
            var members = new List<Recording>(memberIndices.Count);
            for (int m = 0; m < memberIndices.Count; m++)
                if (memberIndices[m] >= 0 && memberIndices[m] < committed.Count)
                    members.Add(committed[memberIndices[m]]);
            Recording tm = committed[transferMemberIndex];
            if (tm == null || !OrbitArrivalTurn.TryFindAirPassBackToSpace(
                    tm, OrbitArrivalTurn.LaterLinePieces(tm, members, plan.RecordedArrivalUT),
                    plan.TargetBody, plan.RecordedArrivalUT, out double firstTouchUT)
                || destTrim.DestinationCut.EndUT <= firstTouchUT)
                return false;
            hold = RetryPlainHoldKeepingDestinationLoiterWhole(
                missionName, extraction, plan, hold, loiterCuts, launchSideCuts, mode, phaseAnchorUT, spanStartUT,
                bodyInfo, effectiveCadence, span, launchHoldPeriodSeconds, parkingTriggerTimesArrival, out cutsUsed);
            return hold.Applied;
        }

        /// <summary>The landing turn's ELIGIBLE line names an arrival that ends in orbit after an air pass, and
        /// where it first meets the air; empty for a landing. Pure.</summary>
        private static string AirPassClause(Recording tm, IReadOnlyList<Recording> members, ReaimMissionPlan plan)
            => OrbitArrivalTurn.LineEndsInOrbitAfterAirPass(
                    tm, OrbitArrivalTurn.LaterLinePieces(tm, members, plan.RecordedArrivalUT),
                    plan.TargetBody, plan.RecordedArrivalUT, out double firstTouchUT)
                ? " airPassUT=" + firstTouchUT.ToString("R", CultureInfo.InvariantCulture)
                : "";
    }
}
