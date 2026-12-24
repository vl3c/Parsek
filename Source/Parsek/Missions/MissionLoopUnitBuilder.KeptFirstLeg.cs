using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight that burned for its target on the way round the Sun (KeptFirstLeg, plan
    // docs/dev/plans/plan-reaim-two-arc-trips.md): whether its loop is aimed from that burn.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// True when the unit's launches are aimed from the burn. Whether they can be is only known once the
        /// arrival, the holds and the launch side are settled, and a loop that cannot must keep today's clock
        /// and segments bit for bit, so the unit is first worked out unseen on copies of the values
        /// <see cref="ApplyReaim"/> would move and read there. One Info line per build of such a flight says
        /// what was decided and why; no other flight is touched. Only a loop switched on since the true transfer
        /// windows (<see cref="Mission.LoopFliesTrueWindows"/>) is asked: an older loop is under way on today's
        /// clock, and a supply route has announced its deliveries on it. Changes nothing itself.
        /// </summary>
        private static bool KeepsFirstLeg(
            Mission mission, MissionStructure structure, IReadOnlyList<Recording> committed, IBodyInfo bodyInfo,
            List<int> memberIndices, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            TransitedBodyRotationMode rotationMode, bool forceFaithful, double spanStartUT, double spanEndUT,
            double referenceUT, in ConstraintExtraction extraction, in ConstraintExtraction departureExtraction,
            double span, RecordingTree tree, MissionTrip trip, int fallMembers,
            double phaseAnchorUT, double effectiveCadence, double effectiveOverlapCadence)
        {
            if (KeptFirstLeg.OffForTesting || !OrbitDepartureTurn.IsSwitchOn || forceFaithful
                || !TryFindKeptFirstLeg(committed, memberIndices, bodyInfo, out KeptFirstLeg found, out string foundId))
                return false;
            if (!mission.LoopFliesTrueWindows)
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim", KeptFirstLeg.FormatLoopLine(
                        mission.Name, foundId, found, KeptFirstLeg.ReasonNotAsked, -1));
                return false;
            }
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
            bool roomToWait = !LandsWithoutWaiting(
                mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex, rotationMode, false, true,
                spanStartUT, spanEndUT, referenceUT, extraction, span, tree, trip, fallMembers,
                phaseAnchorUT, effectiveCadence, effectiveOverlapCadence);
            using (ParsekLog.SuppressScope())
            {
                ApplyReaim(
                    mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex, rotationMode,
                    false, true, roomToWait, spanStartUT, spanEndUT, referenceUT, extraction, span, tree, trip, fallMembers,
                    ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence, ref relaunch, ref plan,
                    ref schedule, ref cuts, ref hold, ref retimedForUT, ref launchHold, ref holdPeriod, ref holdUT, ref descent,
                    ref deorbitUT, ref descentEnd, ref descentDay, ref descentLoiter, ref descentShift, ref conicEnd,
                    ref transferMember, ref firstDeorbitLeg, ref transferId, ref unreservedCadence, ref unreservedAnchor);
                if (plan.HasValue)
                    plan = StampDepartureTurn(
                        mission, tree, trip, committed, memberIndices, departureExtraction, bodyInfo, plan.Value,
                        transferMember, spanStartUT, spanEndUT, phaseAnchorUT, fallMembers, schedule, launchHold);
            }
            // Another member flew an ordinary transfer: that one is aimed, as today.
            if (!plan.HasValue || plan.Value.KeptLeg == null)
                return false;
            ReaimMissionPlan decided = plan.Value;
            double cutEnd = double.NaN;
            for (int c = 0; cuts != null && c < cuts.Count; c++)
                if (cuts[c].EndUT > decided.KeptLeg.ExitUT && cuts[c].StartUT < decided.KeptLeg.BurnUT)
                    cutEnd = cuts[c].EndUT;
            string reason = decided.KeptLeg.DecideLoop(
                KeptFirstLeg.ArrivalRefusal(ReaimPlaybackResolver.MayTurnArrival(decided), decided.OrbitArrivalTurnDecline,
                    decided.LandingTurnDecline, descent != null, out string keepsPlace),
                decided.DepartureTurnEligible ? null : decided.DepartureTurnDecline ?? "not-decided",
                schedule?.MoonLaunch != null, cutEnd);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", KeptFirstLeg.FormatLoopLine(
                    mission.Name, committed[transferMember].RecordingId, decided.KeptLeg, reason,
                    reason == null && schedule.HasValue
                        ? ReaimPlaybackResolver.CountRefusedKeptLaunches(
                            committed[transferMember].OrbitSegments, decided, schedule.Value,
                            KeptFirstLeg.LaunchesAskedAtBuild)
                        : -1,
                    keepsPlace, TurnsInPlace(decided)));
            return reason == null;
        }

        /// <summary>The loiter cuts a loop may make: none in the stay, which is flown whole however many turns
        /// it takes. The planets stand at the burn as they did only when all of it is flown. Pure.</summary>
        internal static List<GhostPlaybackLogic.LoopCut> OutsideTheStay(List<GhostPlaybackLogic.LoopCut> cuts, KeptFirstLeg leg)
            => leg == null ? cuts : cuts.FindAll(c => !(c.EndUT > leg.ExitUT && c.StartUT < leg.BurnUT));

        private static bool TryFindKeptFirstLeg(
            IReadOnlyList<Recording> committed, List<int> memberIndices, IBodyInfo bodyInfo,
            out KeptFirstLeg leg, out string recordingId)
        {
            leg = null;
            recordingId = null;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int index = memberIndices[m];
                Recording r = index >= 0 && index < committed.Count ? committed[index] : null;
                if (r?.OrbitSegments == null || r.OrbitSegments.Count == 0)
                    continue;
                leg = ReaimClassifier.Classify(r.OrbitSegments, bodyInfo, keepFirstLeg: true).KeptLeg;
                recordingId = r.RecordingId;
                if (leg != null)
                    return true;
            }
            return false;
        }

        /// <summary>True on a plan whose launch side turns where it stands: no launch moves, nothing waits.</summary>
        private static bool TurnsInPlace(in ReaimMissionPlan plan) => plan.DepartureTurnInPlace;

        /// <summary>
        /// The turn each window gave the launch side of a loop that turns it in place, for the unit's shift
        /// clocks: the recorded samples round the launch planet take it as the orbits do. Null for a window
        /// that did not turn, and altogether on every other unit.
        /// </summary>
        private static Func<long, LaunchSideTurn> LaunchOrbitTurnOf(
            IReadOnlyList<Recording> committed, int transferMemberIndex,
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, ReaimMemberKey> reaimMemberKeys, IBodyInfo bodyInfo)
        {
            if (!reaimPlan.HasValue || !TurnsInPlace(reaimPlan.Value))
                return null;
            var decisionOf = WindowDecisionOf(
                committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys, out _);
            if (decisionOf == null)
                return null;
            string planet = reaimPlan.Value.LaunchBody;
            double endUT = reaimPlan.Value.RecordedSoiExitUT, day = bodyInfo.RotationPeriod(planet);
            return window =>
            {
                double degrees = decisionOf(window).DepartureTurnDeg;
                return degrees == 0.0 ? null : new LaunchSideTurn(degrees, endUT, planet, day, null, 0.0);
            };
        }
    }
}
