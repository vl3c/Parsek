using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A direct landing on a slowly turning target (LandingAim): every launch turns its way in to the ground,
    // so none needs the room for a whole target day that a landing waiting at the edge reserves.
    internal static partial class MissionLoopUnitBuilder
    {
        // What a window's turned way in has to cancel: the unit's own clock terms, as the span clock reads
        // them from the unit.
        private static LandingTurnHold.Terms LandingHoldTerms(
            in ArrivalHoldPlanner.ArrivalHoldResult hold, double cadenceSeconds)
            => new LandingTurnHold.Terms
            {
                FirstHoldSeconds = hold.HoldSeconds,
                CadenceSeconds = cadenceSeconds,
                TargetDaySeconds = hold.AlignPeriodSeconds,
            };

        // Whether a hold at the target fits the cadence: room for the longest wait, or, where every launch
        // turns its way in to the ground and none waits, for the flight alone. Every room question about a
        // landing's hold goes through here, so a cadence that kept no room is never asked for it.
        private static bool LandingFits(
            double compressedSpanSeconds, double alignPeriodSeconds, double launchHoldPeriodSeconds,
            double cadenceSeconds, bool roomToWaitAtTarget)
            => WholeAlignPeriodFits(
                compressedSpanSeconds, roomToWaitAtTarget ? alignPeriodSeconds : LandingTurnHold.HoldSnapSeconds,
                launchHoldPeriodSeconds, cadenceSeconds);

        // The clock's answer for a landing turn: the turn the window was drawn with. Where every launch turns
        // its way in nothing has room to wait, so a window whose build failed still answers the turn that
        // needs no wait: its ghost shows a step where the way down starts, and lands on its spot.
        private static Func<long, double> LandingTurnAnswer(
            LandingTurnHold.Terms hold, Func<long, ReaimPlaybackResolver.WindowDecision> decisionOf)
            => window =>
            {
                ReaimPlaybackResolver.WindowDecision d = decisionOf(window);
                return d.Reaimed || !hold.EveryWindowTurns ? d.OrbitArrivalTurnDeg : hold.GroundTurn(window);
            };

        /// <summary>
        /// True when every launch of the unit turns its way in to its landing place
        /// (<see cref="LandingTurnHold.Terms.EveryWindowTurns"/>), so its launches need no room to wait at the
        /// target and fly every transfer window. Whether the landing may turn is only known once the holds
        /// and the arrival are settled, so the unit is first worked out unseen without that room, on copies of
        /// the values <see cref="ApplyReaim"/> would move. Asked only of a unit that touches the ground of a
        /// slowly turning body, and never of a run that finishes on the earlier rules, whose landings wait.
        /// Changes nothing itself.
        /// </summary>
        private static bool LandsWithoutWaiting(
            Mission mission, MissionStructure structure, IReadOnlyList<Recording> committed, IBodyInfo bodyInfo,
            List<int> memberIndices, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            TransitedBodyRotationMode rotationMode, bool forceFaithful, bool keepFirstLeg, in UnitTiming timing,
            double spanStartUT, double spanEndUT, double referenceUT, in ConstraintExtraction extraction,
            double span, RecordingTree tree, MissionTrip trip, int fallMembers,
            double phaseAnchorUT, double effectiveCadence, double effectiveOverlapCadence)
        {
            if (timing.EarlierRules || forceFaithful || extraction.Constraints == null || !extraction.Constraints.Exists(c =>
                    c.Kind == ConstraintKind.Rotation && c.PeriodSeconds > LandingTurnHold.SlowTargetDaySeconds))
                return false;
            MissionRelaunchSchedule relaunch = null;
            ReaimMissionPlan? plan = null;
            ReaimWindowPlanner.ReaimWindowSchedule? schedule = null;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = null;
            ArrivalHoldPlanner.ArrivalHoldResult hold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            bool launchHold = false;
            double holdPeriod = double.NaN, holdUT = double.NaN, retimedForUT = double.NaN;
            int[] descent = null;
            double deorbitUT = double.NaN, descentEnd = double.NaN, descentDay = double.NaN, descentLoiter = double.NaN,
                descentShift = double.NaN, conicEnd = double.NaN, firstDeorbitLeg = double.NaN,
                unreservedCadence = double.NaN, unreservedAnchor = double.NaN;
            int transferMember = -1;
            string transferId = null;
            using (ParsekLog.SuppressScope())
                ApplyReaim(
                    mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex, rotationMode,
                    false, keepFirstLeg, timing, false, spanStartUT, spanEndUT, referenceUT, extraction, span, tree, trip, fallMembers,
                    ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence, ref relaunch, ref plan,
                    ref schedule, ref cuts, ref hold, ref retimedForUT, ref launchHold, ref holdPeriod, ref holdUT, ref descent,
                    ref deorbitUT, ref descentEnd, ref descentDay, ref descentLoiter, ref descentShift, ref conicEnd,
                    ref transferMember, ref firstDeorbitLeg, ref transferId, ref unreservedCadence, ref unreservedAnchor);
            return plan.HasValue && plan.Value.LandingHold.EveryWindowTurns;
        }
    }
}
