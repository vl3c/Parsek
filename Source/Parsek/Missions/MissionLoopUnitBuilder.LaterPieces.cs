using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The later-piece turn's build half (W1 step D, todo REAIM-LATER-PIECE-TURN): identify the
    // transfer member's later pieces of the same vessel line from the tree's mission structure,
    // hand the arrival-turn decisions their exemption when the use's switch is on, and say once per
    // unit, while a switch is off, that a unit would have used it.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// One step forward along a vessel line in <paramref name="structure"/>: the leg's sequence
        /// successor (same chain run) when no other controlled vessel leaves the leg and the leg
        /// does not end at a dock, board or undock; else, at the leg's switch continuation, its one
        /// continuing child (not an EVA kerbal, not an anchored offshoot). Null where the line ends
        /// or a fence stops it, with <paramref name="fence"/> naming the branch point type that
        /// stopped it (lower case), or <c>split</c> for another controlled vessel leaving at the
        /// boundary. Debris children are not legs and never fence. Pure.
        /// </summary>
        internal static string StepVesselLineForward(MissionStructure structure, string legId, out string fence)
        {
            fence = null;
            if (structure == null || legId == null || !structure.LegsById.TryGetValue(legId, out MissionLeg leg))
                return null;
            BranchPointType? end = leg.EndBranchPointType;
            if (end == BranchPointType.Dock || end == BranchPointType.Board || end == BranchPointType.Undock
                || end == BranchPointType.EVA)
            {
                fence = end.Value.ToString().ToLowerInvariant();
                return null;
            }
            string single = null;
            int others = 0;
            for (int c = 0; c < leg.BranchChildIds.Count; c++)
            {
                string cid = leg.BranchChildIds[c];
                if (cid == null || string.Equals(cid, leg.SequenceNextId, StringComparison.Ordinal))
                    continue;
                others++;
                single = cid;
            }
            if (leg.SequenceNextId != null)
            {
                if (others > 0)
                {
                    fence = "split";
                    return null;
                }
                return leg.SequenceNextId;
            }
            if (end == BranchPointType.VesselSwitchContinuation && others == 1
                && structure.LegsById.TryGetValue(single, out MissionLeg child)
                && string.IsNullOrEmpty(child.EvaCrewName) && !child.IsAnchoredOffshoot)
                return single;
            if (end.HasValue && end.Value != BranchPointType.Terminal)
                fence = end.Value.ToString().ToLowerInvariant();
            return null;
        }

        /// <summary>
        /// The unit's later pieces (<see cref="OrbitArrivalTurn.IdentifyLaterPieces"/>) with the
        /// structure walk as the forward step, and one Verbose line naming the result when the line
        /// has any (<paramref name="quiet"/>: asked ahead of the build's own call, no line). Pure apart from the log.
        /// </summary>
        internal static LaterPieceSet IdentifyUnitLaterPieces(
            string missionName, MissionStructure structure, IReadOnlyList<Recording> committed,
            IReadOnlyList<int> memberIndices, Recording transferMember, ReaimMissionPlan plan, IBodyInfo bodyInfo,
            bool quiet = false)
        {
            IBodyInfo bodies = bodyInfo;
            var inputs = new OrbitArrivalTurn.LaterPieceInputs
            {
                TargetBody = plan.TargetBody,
                RecordedArrivalUT = plan.RecordedArrivalUT,
                TransferMember = transferMember,
                Committed = committed,
                MemberIndices = memberIndices,
                Forward = (string id, out string fence) => StepVesselLineForward(structure, id, out fence),
                ReferenceBodyOf = bodies != null ? (Func<string, string>)(b => bodies.ReferenceBodyName(b)) : null,
                TargetRotationPeriodSeconds = bodies != null && !string.IsNullOrEmpty(plan.TargetBody)
                    ? bodies.RotationPeriod(plan.TargetBody) : double.NaN,
            };
            LaterPieceSet set = OrbitArrivalTurn.IdentifyLaterPieces(inputs);
            if (set.Use != LaterPieceUse.None && !quiet && !SuppressLogging)
                ParsekLog.Verbose("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' later pieces " +
                    $"use={OrbitArrivalTurn.PieceUseToken(set.Use)} " +
                    $"line={set.LineIndices.Length.ToString(CultureInfo.InvariantCulture)} " +
                    (set.Decline == null
                        ? $"accepted={set.AcceptedIds.Length.ToString(CultureInfo.InvariantCulture)} " +
                          $"turned={set.TurnedIds.Length.ToString(CultureInfo.InvariantCulture)}" +
                          (set.TurnedIds.Length > 0 ? $" [{string.Join(",", set.TurnedIds)}]" : "")
                        : $"declined reason={set.Decline} piece={set.DeclinedPieceId}") +
                    $" switch={(OrbitArrivalTurn.IsPieceSwitchOn(set) ? "on" : "off")}");
            return set;
        }

        /// <summary>The orbit turn's piece inputs: the line's pieces and whether they were accepted,
        /// only while the switch is on for a re-fly line (null otherwise).
        /// Pure.</summary>
        internal static List<Recording> OrbitTurnLinePieces(
            LaterPieceSet set, IReadOnlyList<Recording> committed, out bool accepted)
        {
            accepted = set != null && set.Accepted;
            if (set == null || set.Use != LaterPieceUse.ParkedRefly
                || !OrbitArrivalTurn.IsPieceSwitchOn(set))
                return null;
            return OrbitArrivalTurn.PieceRecordings(set, committed, set.LineIndices);
        }

        /// <summary>The landing turn's piece exemption: the turned pieces of an accepted landing
        /// line, only while the landing piece switch is on (null otherwise). Pure.</summary>
        internal static List<Recording> LandingTurnLinePieces(LaterPieceSet set, IReadOnlyList<Recording> committed)
        {
            if (set == null || set.Use != LaterPieceUse.Landing || !set.Accepted
                || !OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.Landing))
                return null;
            return OrbitArrivalTurn.PieceRecordings(set, committed, set.TurnedIndices);
        }

        /// <summary>
        /// The transfer member the switched-on pieces turn with (W1 step E2; the launch pieces too): the
        /// committed recording at <paramref name="transferMemberIndex"/> when a set is switched on,
        /// else null. The landing turn leaves the unit's S4 transfer id unset, so the piece readers
        /// need their own link to the window they turn by. Pure.
        /// </summary>
        internal static Recording ResolveLaterPieceTransfer(
            IReadOnlyList<Recording> committed, int transferMemberIndex, ReaimMissionPlan? plan)
        {
            if (!plan.HasValue || !plan.Value.SubstitutesPieces)
                return null;
            if (committed == null || transferMemberIndex < 0 || transferMemberIndex >= committed.Count)
                return null;
            Recording transfer = committed[transferMemberIndex];
            return transfer != null && !string.IsNullOrEmpty(transfer.RecordingId) ? transfer : null;
        }

        /// <summary>
        /// The set the unit keeps after its turn decisions: switched on (substituted at playback)
        /// when the use's switch is on, the set was accepted with at least one turned piece, and the
        /// use's turn is eligible; else as identified (off). While the switch is off, an accepted set
        /// whose decision failed only on its pieces (<paramref name="wouldTurnWithPieces"/>) writes
        /// one Info line per mission and use (rate-limited) naming the pieces the switch would turn.
        /// Pure apart from the log.
        /// </summary>
        internal static LaterPieceSet SettleLaterPieces(
            string missionName, LaterPieceSet set, bool turnEligible, bool wouldTurnWithPieces)
        {
            if (set == null || set.Use == LaterPieceUse.None || !set.Accepted || set.TurnedIds.Length == 0)
                return set;
            if (OrbitArrivalTurn.IsPieceSwitchOn(set))
            {
                if (!turnEligible)
                    return set;
                if (!OrbitArrivalTurn.PieceTurnHasRotationPeriod(set.Use, set.TargetRotationPeriodSeconds))
                {
                    if (!SuppressLogging)
                        ParsekLog.Info("Reaim",
                            $"MissionLoopUnit: mission='{missionName}' later pieces not switched on: " +
                            $"use={OrbitArrivalTurn.PieceUseToken(set.Use)} reason=rotation-period-unknown " +
                            $"period={set.TargetRotationPeriodSeconds.ToString("R", CultureInfo.InvariantCulture)}");
                    return set;
                }
                return set.WithSwitch(true, new ulong[set.TurnedIds.Length]);
            }
            if (wouldTurnWithPieces && !SuppressLogging)
            {
                string use = OrbitArrivalTurn.PieceUseToken(set.Use);
                ParsekLog.InfoRateLimited("Reaim", "later-piece-switch-off|" + missionName + "|" + use,
                    $"MissionLoopUnit: mission='{missionName}' later-piece switch off: the {use} turn would " +
                    $"take {set.TurnedIds.Length.ToString(CultureInfo.InvariantCulture)} later piece(s) " +
                    $"[{string.Join(",", set.TurnedIds)}]; today's look", 3600.0);
            }
            return set;
        }

        /// <summary>True when the switch is off, the set is a parked-ship re-fly line that was
        /// accepted, and the orbit turn declined only because of its pieces (the same decision with
        /// the pieces exempted is eligible). Pure.</summary>
        internal static bool WouldOrbitTurnTakePieces(
            OrbitArrivalTurn.EligibilityInputs inputs, string decline, LaterPieceSet set, IReadOnlyList<Recording> committed)
        {
            if (decline != OrbitArrivalTurn.ReasonMemberAtTarget || set == null
                || set.Use != LaterPieceUse.ParkedRefly || !set.Accepted
                || OrbitArrivalTurn.IsPieceSwitchOn(set))
                return false;
            inputs.LinePieces = OrbitArrivalTurn.PieceRecordings(set, committed, set.AcceptedIndices);
            inputs.LinePiecesAccepted = true;
            return OrbitArrivalTurn.DecideEligibility(inputs) == null;
        }

        /// <summary>True when the switch is off, the set is an accepted landing line with turned
        /// pieces, and the landing turn declined only because of them (the same decision with the
        /// turned pieces exempted is eligible). Pure.</summary>
        internal static bool WouldLandingTurnTakePieces(
            OrbitArrivalTurn.LandingEligibilityInputs inputs, string decline, LaterPieceSet set,
            IReadOnlyList<Recording> committed)
        {
            if (decline != OrbitArrivalTurn.ReasonPieceHasConic || set == null
                || set.Use != LaterPieceUse.Landing || !set.Accepted || set.TurnedIds.Length == 0
                || OrbitArrivalTurn.IsPieceSwitchOn(set))
                return false;
            inputs.TurnedLinePieces = OrbitArrivalTurn.PieceRecordings(set, committed, set.TurnedIndices);
            return OrbitArrivalTurn.DecideLandingEligibility(inputs) == null;
        }

        /// <summary>
        /// The window-cache digest of each turned piece of a switched-on set, computed once per unit
        /// build (<see cref="ReaimWindowDigest.Compute"/> over the piece's own segments, the plan and
        /// the schedule, mixed with the shape of its sections and points); the plan unchanged when no
        /// set is switched on. Pure.
        /// </summary>
        internal static ReaimMissionPlan? StampLaterPieceDigests(
            IReadOnlyList<Recording> committed, ReaimMissionPlan? plan, ReaimWindowPlanner.ReaimWindowSchedule? schedule,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (!plan.HasValue || !schedule.HasValue || committed == null)
                return plan;
            if (!plan.Value.SubstitutesPieces)
                return plan;
            ReaimMissionPlan stamped = plan.Value;
            stamped.ClockCuts = cuts?.Select(c => new KeptFirstLeg.LeftOutTurns { StartUT = c.StartUT, LengthSeconds = c.LengthSeconds }).ToArray();
            stamped.LaterPieces = StampPieceDigests(committed, plan.Value.LaterPieces, plan.Value, schedule.Value);
            stamped.LaunchPieces = StampPieceDigests(committed, plan.Value.LaunchPieces, stamped, schedule.Value);
            stamped.ClimbPieces = StampPieceDigests(committed, plan.Value.ClimbPieces, stamped, schedule.Value);
            return stamped;
        }

        private static LaterPieceSet StampPieceDigests(
            IReadOnlyList<Recording> committed, LaterPieceSet set, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            if (set == null || !set.SwitchOn)
                return set;
            var digests = new ulong[set.TurnedIds.Length];
            for (int k = 0; k < set.TurnedIndices.Length; k++)
            {
                int idx = set.TurnedIndices[k];
                Recording piece = idx >= 0 && idx < committed.Count ? committed[idx] : null;
                if (piece == null)
                    continue;
                ulong h = ReaimWindowDigest.Compute(piece.OrbitSegments, plan, schedule);
                IReadOnlyList<KeptFirstLeg.LeftOutTurns> cuts = plan.ClockCutsOf(set.TurnedIds[k]);
                for (int c = 0; cuts != null && c < cuts.Count; c++)
                    h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, cuts[c].StartUT), cuts[c].LengthSeconds);
                digests[k] = OrbitArrivalTurn.MixPieceShape(h, piece);
            }
            return set.WithSwitch(true, digests);
        }
    }
}
