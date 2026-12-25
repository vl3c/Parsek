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
        /// and segments bit for bit, so the unit is first worked out unseen on a copy of
        /// <paramref name="launch"/> and read there. One Info line per build of such a flight says
        /// what was decided and why; no other flight is touched. A run finished on the earlier rules keeps none.
        /// Changes nothing itself.
        /// </summary>
        private static bool KeepsFirstLeg(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            IReadOnlyList<Recording> committed = request.Committed;
            if (request.Settings.FollowsEarlierRules || KeptFirstLeg.OffForTesting || !OrbitDepartureTurn.IsSwitchOn
                || request.ForceFaithful || !FindsKeptFirstLeg(committed, request.MemberIndices, request.Bodies))
                return false;
            LaunchPlan trial = launch.Copy();
            string moonRefusal = MoonArrivalRefusal(request, true, launch);
            bool roomToWait = !LandsWithoutWaiting(request, true, moonRefusal, launch);
            using (ParsekLog.SuppressScope())
            {
                ApplyReaim(request, true, moonRefusal, roomToWait, trial);
                if (trial.Reaim.HasValue)
                    trial.Reaim = StampDepartureTurn(request, trial);
            }
            // Another member flew an ordinary transfer: that one is aimed, as today.
            if (!trial.Reaim.HasValue || trial.Reaim.Value.KeptLeg == null)
                return false;
            ReaimMissionPlan decided = trial.Reaim.Value;
            double cutEnd = double.NaN;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = trial.LoiterCuts;
            for (int c = 0; cuts != null && c < cuts.Count; c++)
                if (cuts[c].EndUT > decided.KeptLeg.ExitUT && cuts[c].StartUT < decided.KeptLeg.BurnUT
                    && !IsCutOf(decided.KeptLeg, cuts[c]))
                    cutEnd = cuts[c].EndUT;
            string reason = decided.KeptLeg.DecideLoop(
                KeptFirstLeg.ArrivalRefusal(ReaimPlaybackResolver.MayTurnArrival(decided), decided.OrbitArrivalTurnDecline,
                    decided.LandingTurnDecline, trial.Descent.MemberIndices != null, out string keepsPlace),
                decided.DepartureTurnEligible || decided.MoonTurnEligible ? null : decided.DepartureTurnDecline ?? "not-decided",
                trial.ReaimSchedule?.MoonLaunch?.LaunchMoon != null, cutEnd);
            // Only the words of the line below: at several moons each launch asked costs a tenth of a second and more.
            bool count = reason == null && trial.ReaimSchedule.HasValue && !(decided.MoonAim is MoonsArrivalAim);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", KeptFirstLeg.FormatLoopLine(
                    mission.Name, committed[trial.TransferMemberIndex].RecordingId, decided.KeptLeg, reason,
                    count
                        ? ReaimPlaybackResolver.CountRefusedKeptLaunches(
                            ReaimFlightRows.BuiltFrom(decided.FlightRows, committed[trial.TransferMemberIndex].RecordingId,
                                committed[trial.TransferMemberIndex].OrbitSegments), decided, trial.ReaimSchedule.Value,
                            KeptFirstLeg.LaunchesAskedAtBuild)
                        : -1,
                    keepsPlace, TurnsInPlace(decided) ? "in-place"
                        : trial.ReaimSchedule?.MoonLaunch?.Ground != null ? "hour" : "early"));
            return reason == null;
        }

        /// <summary>The loiter cuts of a loop, in order: in the stay the leg's own
        /// (<see cref="KeptFirstLeg.Cuts"/>) take the place of the ordinary ones, which keep one turn and would
        /// not move the windows. Pure.</summary>
        internal static List<GhostPlaybackLogic.LoopCut> WithTheStaysOwn(List<GhostPlaybackLogic.LoopCut> cuts, KeptFirstLeg leg)
        {
            if (leg == null)
                return cuts;
            List<GhostPlaybackLogic.LoopCut> all = cuts.FindAll(c => !(c.EndUT > leg.ExitUT && c.StartUT < leg.BurnUT));
            foreach (KeptFirstLeg.LeftOutTurns turns in leg.Cuts)
                all.Add(new GhostPlaybackLogic.LoopCut { StartUT = turns.StartUT, LengthSeconds = turns.LengthSeconds });
            all.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            return all;
        }

        private static bool IsCutOf(KeptFirstLeg leg, GhostPlaybackLogic.LoopCut cut)
        {
            for (int i = 0; i < leg.Cuts.Count; i++)
                if (leg.Cuts[i].StartUT == cut.StartUT && leg.Cuts[i].LengthSeconds == cut.LengthSeconds)
                    return true;
            return false;
        }

        /// <summary>
        /// How long one run of a loop plays when it leaves whole turns round the Sun out, NaN when it leaves none
        /// out. The windows it needs are counted from this, not from the recorded span: a wait of five turns
        /// would make it fly every eighteenth. Every cut up to the arrival counts; one at the target may still be
        /// made shorter. Pure.
        /// </summary>
        private static double SpanWithoutTheStay(
            in LaunchPlanRequest request, in ReaimMissionPlan plan, List<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (plan.KeptLeg == null || plan.KeptLeg.Cuts.Count == 0)
                return double.NaN;
            double arrivalUT = plan.RecordedArrivalUT, played = request.Span;
            for (int c = 0; c < cuts.Count; c++)
                if (cuts[c].EndUT <= arrivalUT)
                    played -= cuts[c].LengthSeconds;
            return played;
        }

        private static bool FindsKeptFirstLeg(
            IReadOnlyList<Recording> committed, List<int> memberIndices, IBodyInfo bodyInfo)
        {
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int index = memberIndices[m];
                Recording r = index >= 0 && index < committed.Count ? committed[index] : null;
                if (r?.OrbitSegments == null || r.OrbitSegments.Count == 0)
                    continue;
                if (ReaimClassifier.Classify(r.OrbitSegments, bodyInfo, keepFirstLeg: true).KeptLeg != null)
                    return true;
            }
            return TryReadCutTransfer(committed, memberIndices, bodyInfo, true, out ReaimMissionPlan cut, out _, out _)
                && cut.KeptLeg != null;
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
