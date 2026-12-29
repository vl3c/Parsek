using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The build half of the other ships of a turned arrival (OrbitArrivalTurn.Companions.cs): what their rule
    // reads of the unit's clock, and the one set every reader turns them from.
    internal static partial class MissionLoopUnitBuilder
    {
        // The shift the unit's clock will give samples before a cut of the parking orbit at the target, and why
        // it gives none. Pure.
        private static ArrivalCutShift ArrivalCutShiftOf(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, ReaimMissionPlan plan,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            bool descentTrigger, IBodyInfo bodyInfo, double retimedForUT, out double removedSeconds, out string reason)
        {
            if (plan.CutOverTheGround is GhostPlaybackLogic.LoopCut cut)
            {
                removedSeconds = cut.LengthSeconds;
                reason = "cut-over-the-ground";
                return null;
            }
            // Past a moon that does not go round with the ground a window waits up to a lap of that moon, and still lands on
            // its recorded place (PassedMoonClock).
            bool holdsForTheGround = hold.Applied && !hold.IsStationHold && !hold.IsJointHold && !hold.IsConfigHold
                && (hold.AlignPeriodSeconds == bodyInfo.RotationPeriod(plan.TargetBody)
                    || (plan.MoonAim as MoonArrivalAim)?.PassedWithTurns != null);
            return GhostPlaybackLogic.DecideArrivalCutShift(
                cuts, plan.RecordedArrivalUT, plan.TargetBody, descentTrigger, holdsForTheGround, committed,
                memberIndices, bodyInfo.ReferenceBodyName, out removedSeconds, out reason, retimedForUT);
        }

        /// <summary>Lets the landing turn take the unit's other ships, and tells it whose samples before a cut
        /// of the parking orbit at the target the clock shifts back.</summary>
        private static void AskForCompanions(
            ref OrbitArrivalTurn.LandingEligibilityInputs inputs, IReadOnlyList<Recording> committed,
            ReaimMissionPlan plan, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts,
            in ArrivalHoldPlanner.ArrivalHoldResult hold, bool descentTrigger, IBodyInfo bodyInfo, double retimedForUT)
        {
            inputs.TurnsCompanions = OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.Landing);
            // The ground stands to them as recorded, before that cut too.
            if (plan.CutOverTheGround.HasValue)
                inputs.CutIsTakenBackFor = _ => true;
            ArrivalCutShift shift = ArrivalCutShiftOf(committed, new List<int>(inputs.MemberIndices), plan, cuts, hold,
                descentTrigger, bodyInfo, retimedForUT, out double _, out string _);
            if (shift == null)
                return;
            inputs.CutIsTakenBackFor = r =>
            {
                for (int c = 0; c < committed.Count; c++)
                    if (ReferenceEquals(committed[c], r))
                        return shift.Covers(c);
                return false;
            };
        }

        /// <summary>
        /// <paramref name="set"/> with the other ships that turn with an eligible arrival, switched on: the same
        /// per-window substitution turns them on the map and in flight. The set itself when there are none.
        /// <paramref name="use"/>: a landing, whose clock waits the turn, or a ship that stays in orbit (<see cref="LaterPieceUse.ParkedRefly"/>).
        /// Pure apart from the log.
        /// </summary>
        internal static LaterPieceSet AddCompanions(
            string missionName, LaterPieceUse use, LaterPieceSet set, IReadOnlyList<Recording> companions,
            IReadOnlyList<Recording> committed, double targetDaySeconds)
        {
            if (companions == null || companions.Count == 0)
                return set;
            var ids = new List<string>();
            var indices = new List<int>();
            var recordings = new List<Recording>();
            // The line's own pieces, when its rule took them.
            if (set != null && set.SwitchOn)
            {
                ids.AddRange(set.TurnedIds);
                indices.AddRange(set.TurnedIndices);
                recordings.AddRange(set.TurnedRecordings);
            }
            int ofTheLine = ids.Count;
            for (int c = 0; c < committed.Count; c++)
            {
                if (committed[c] == null || indices.Contains(c))
                    continue;
                for (int k = 0; k < companions.Count; k++)
                    if (ReferenceEquals(companions[k], committed[c]))
                    {
                        ids.Add(committed[c].RecordingId);
                        indices.Add(c);
                        recordings.Add(committed[c]);
                        break;
                    }
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' other ships turn with the {(use == LaterPieceUse.Landing ? "landing" : "arrival")}: " +
                    $"{(ids.Count - ofTheLine).ToString(CultureInfo.InvariantCulture)} " +
                    $"[{string.Join(",", ids.GetRange(ofTheLine, ids.Count - ofTheLine))}]");
            return new LaterPieceSet(use, set != null ? set.LineIndices : null,
                set != null && set.SwitchOn ? set.AcceptedIds : ids.ToArray(),
                set != null && set.SwitchOn ? set.AcceptedIndices : indices.ToArray(),
                ids.ToArray(), indices.ToArray(), recordings.ToArray(), null, null, targetDaySeconds, true,
                new ulong[ids.Count]);
        }
    }
}
