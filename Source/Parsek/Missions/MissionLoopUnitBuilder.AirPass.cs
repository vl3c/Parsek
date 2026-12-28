using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // An arrival that brakes in the target's air and goes back to space (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP):
    // the hold at the SOI edge puts the planet under the whole recorded arrival only while nothing flown at the
    // target is cut, before the pass (a capture burn is recorded over the ground too) or after it.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The arrival hold with the destination loiter whole
        /// (<see cref="RetryPlainHoldKeepingDestinationLoiterWhole"/>) for a unit that flies through the target's
        /// air and goes back to space, whether its re-timed loiter cut (<paramref name="destTrim"/>) comes
        /// before the pass or after it: until a cut ends the planet stands off by the cut's rotation. Also for a
        /// unit that brakes low over a target with no air and stays in orbit, but only where the landing turn then
        /// takes it: the re-timed cut already serves everything else such a unit flies there (a lander, a kerbal).
        /// False, and the re-timed cut stands, for every other unit and where the cadence has no room for the
        /// whole loiter.
        /// Pure apart from the log.
        /// </summary>
        private static bool KeepLoiterAfterAirPassWhole(
            Mission mission, RecordingTree tree, MissionStructure structure, IReadOnlyList<Recording> committed,
            IReadOnlyList<int> memberIndices, int transferMemberIndex, ConstraintExtraction extraction, ReaimMissionPlan plan,
            in DestinationLoiterTrim.DestinationLoiterTrimResult destTrim,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, double phaseAnchorUT, double spanStartUT, double spanEndUT,
            IBodyInfo bodyInfo, double effectiveCadence, double span, double launchHoldPeriodSeconds,
            bool descDirectPath, bool descentTriggerEngaged, bool roomToWaitAtTarget, bool turnsPastMoons, bool landsWithItsProbes,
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
            if (tm == null)
                return false;
            List<Recording> line = OrbitArrivalTurn.LaterLinePieces(tm, members, plan.RecordedArrivalUT);
            bool throughTheAir = OrbitArrivalTurn.TryFindAirPassBackToSpace(
                tm, line, plan.TargetBody, plan.RecordedArrivalUT, out double _);
            if (!throughTheAir && !OrbitArrivalTurn.LineEndsInOrbitAfterAirPass(
                    tm, line, plan.TargetBody, plan.RecordedArrivalUT, out double _))
                return false;
            ArrivalHoldPlanner.ArrivalHoldResult wholeHold = RetryPlainHoldKeepingDestinationLoiterWhole(
                mission.Name, extraction, plan, hold, loiterCuts, launchSideCuts, mode, phaseAnchorUT, spanStartUT,
                bodyInfo, effectiveCadence, span, launchHoldPeriodSeconds, !descDirectPath && descentTriggerEngaged,
                out IReadOnlyList<GhostPlaybackLogic.LoopCut> wholeCuts, roomToWaitAtTarget);
            if (!wholeHold.Applied)
                return false;
            if (!throughTheAir)
            {
                DestinationConstraintExtractor.DestinationConstraintSet destSet =
                    DestinationConstraintExtractor.ExtractDestinationConstraints(
                        extraction.Constraints, plan.TargetBody, bodyInfo);
                // The turn is decided after the direct path's fence, so ask as the fence will answer for this
                // hold and these cuts: a trigger the hold replaces is not in the turn's way.
                double cutSeconds = GhostPlaybackLogic.TotalCutLength(wholeCuts);
                bool triggerStays = descentTriggerEngaged && (!descDirectPath
                    || DescentTrigger.KeepsGeometricShift(DescentTrigger.DecideDirectPathTrigger(
                        true, true, wholeHold, destSet.HasLandingRotation,
                        destSet.HasStation && !destSet.HasLandingRotation,
                        cutSeconds > 0.0 && cutSeconds < span ? span - cutSeconds : span,
                        launchHoldPeriodSeconds, effectiveCadence, roomToWaitAtTarget)));
                OrbitArrivalTurn.LandingEligibilityInputs asked = LandingTurnInputs(
                    plan, destSet, mode, bodyInfo, wholeHold, wholeCuts, spanStartUT, spanEndUT, effectiveCadence,
                    launchHoldPeriodSeconds, triggerStays, memberIndices, tm, members,
                    CollectLoopRiders(committed, memberIndices, tree));
                // These came with 1.0.7.
                asked.TurnsPastMoons = turnsPastMoons;
                asked.FollowsAnchorsThroughSplits = landsWithItsProbes;
                asked.StagesMayLeaveFromUT = landsWithItsProbes ? spanEndUT : (double?)null;
                // The same ship flown on later is part of the line the turn takes along. Another ship at the
                // target is not asked for (TurnsCompanions stays off): the cut serves its way down.
                asked.TurnedLinePieces = LandingTurnLinePieces(IdentifyUnitLaterPieces(
                    mission.Name, structure, committed, memberIndices, tm, plan, bodyInfo, quiet: true), committed);
                string decline = OrbitArrivalTurn.DecideLandingEligibility(asked);
                if (decline != null)
                {
                    if (!SuppressLogging)
                        ParsekLog.Info("Reaim",
                            $"MissionLoopUnit: mission='{mission.Name}' destination loiter stays cut after a low " +
                            $"pass over {plan.TargetBody}: the landing turn would not take it, reason={decline}");
                    return false;
                }
            }
            hold = wholeHold;
            cutsUsed = wholeCuts;
            return true;
        }

        /// <summary>What the landing turn's rule reads of a unit
        /// (<see cref="OrbitArrivalTurn.DecideLandingEligibility(in OrbitArrivalTurn.LandingEligibilityInputs)"/>)
        /// for one arrival hold and one cut list; the later line pieces are the caller's. Pure.</summary>
        private static OrbitArrivalTurn.LandingEligibilityInputs LandingTurnInputs(
            ReaimMissionPlan plan, DestinationConstraintExtractor.DestinationConstraintSet destSet,
            TransitedBodyRotationMode mode, IBodyInfo bodyInfo, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, double spanStartUT, double spanEndUT,
            double cadenceSeconds, double launchHoldPeriodSeconds, bool descentTriggerEngaged,
            IReadOnlyCollection<int> memberIndices, Recording transferMember,
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders)
            => new OrbitArrivalTurn.LandingEligibilityInputs
            {
                TargetBody = plan.TargetBody,
                CommonAncestor = plan.CommonAncestor,
                RecordedArrivalUT = plan.RecordedArrivalUT,
                DepartedFromHeliocentricPark = plan.DepartedFromHeliocentricPark,
                DescentTriggerEngaged = descentTriggerEngaged,
                HasStation = destSet.HasStation,
                ConstrainedMoonCount = destSet.ConstrainedMoonCount,
                DropMode = mode == TransitedBodyRotationMode.Drop,
                HoldApplied = hold.Applied,
                HoldIsPlainRotation = !hold.IsStationHold && !hold.IsJointHold && !hold.IsConfigHold,
                HoldSeconds = hold.HoldSeconds,
                HoldAlignPeriodSeconds = hold.AlignPeriodSeconds,
                HoldAtUT = hold.HoldAtUT,
                TargetRotationPeriodSeconds = bodyInfo.RotationPeriod(plan.TargetBody),
                CompressedSpanSeconds = GhostPlaybackLogic.CompressSpanUT(spanEndUT, cuts)
                    - GhostPlaybackLogic.CompressSpanUT(spanStartUT, cuts),
                CadenceSeconds = cadenceSeconds,
                LaunchHoldPeriodSeconds = Math.Abs(launchHoldPeriodSeconds),
                TransferMember = transferMember,
                Members = members,
                LoopRiders = riders,
                MemberIndices = memberIndices,
                ReferenceBodyOf = bodyInfo.ReferenceBodyName,
                LoiterCutEndUTs = LoiterCutEndUTs(cuts),
            };

        /// <summary>The landing turn's ELIGIBLE line names an arrival that ends in orbit after an air pass (or a low
        /// pass over a target with no air), and where that starts; empty for a landing. Pure.</summary>
        private static string AirPassClause(Recording tm, IReadOnlyList<Recording> members, ReaimMissionPlan plan)
            => OrbitArrivalTurn.LineEndsInOrbitAfterAirPass(
                    tm, OrbitArrivalTurn.LaterLinePieces(tm, members, plan.RecordedArrivalUT),
                    plan.TargetBody, plan.RecordedArrivalUT, out double firstTouchUT)
                ? " airPassUT=" + firstTouchUT.ToString("R", CultureInfo.InvariantCulture)
                : "";
    }
}
