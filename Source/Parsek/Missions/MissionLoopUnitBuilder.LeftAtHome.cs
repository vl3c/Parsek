using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The ships and stages a flight to another planet leaves in orbit at home (GhostPlaybackLogic.LeftAtHome.cs).
    internal static partial class MissionLoopUnitBuilder
    {
        // How much longer or shorter than recorded a launch may take to its landing, as a share of the way there: a fifth for
        // the way itself, and the waits on top.
        private const double LongestLeadShare = 0.25;

        /// <summary>
        /// Names the ships and stages that only go round one orbit of the launch planet or of a moon of it once the ship has
        /// left (<see cref="ReaimMissionPlan.GoOnAtHome"/>). One that meets something there, burns or comes down keeps the
        /// loop clock. One whose recording ended before that, as of a probe nobody flew, is drawn on round the orbit it was left
        /// on (<paramref name="drawn"/>, <see cref="LoopTails"/>). Pure apart from the log.
        /// </summary>
        private static ReaimMissionPlan? StampLeftAtHome(
            in LaunchPlanRequest request, LaunchPlan launch,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn)
        {
            if (!(launch.Reaim is ReaimMissionPlan plan) || launch.RelaunchSchedule != null || launch.Parted != null
                || !(plan.RecordedArrivalUT > plan.RecordedSoiExitUT))
                return launch.Reaim;
            IReadOnlyList<Recording> committed = request.Committed;
            double exitUT = plan.RecordedSoiExitUT;
            IBodyInfo bodies = request.Bodies;
            bool IsAtHome(string body) => body != null && (body == plan.LaunchBody || bodies.ReferenceBodyName(body) == plan.LaunchBody);
            var ships = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var left = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec?.RecordingId == null)
                    continue;
                if (!(rec.EndUT > exitUT + 1.0))
                {
                    if (rec.TerminalStateValue == TerminalState.Orbiting
                        && drawn.TryGetValue(i, out GhostPlaybackLogic.LoopUnit.MemberWindow window) && window.EndUT > exitUT + 1.0
                        && window.RecordedEndUT <= exitUT + 1.0 && window.NextRecordingId == null && window.StationTail == null
                        && IsAtHome(RecordedEndOrbit.LastRecordedBody(rec)))
                        left.Add(rec.RecordingId);
                    continue;
                }
                bool isDrawn = request.MemberWindowByIndex.ContainsKey(i)
                    || (rec.IsDebris && request.MemberWindowByIndex.ContainsKey(rec.LoopSyncParentIdx));
                if (isDrawn)
                    AddRow(ships, rec, i);
            }
            double longest = LongestLeadShare * (plan.RecordedArrivalUT - exitUT);
            foreach (List<int> rows in ships.Values)
            {
                rows.RemoveAll(i => !(committed[i].EndUT > exitUT));
                string body = null;
                foreach (int i in rows)
                    if (GhostPlaybackLogic.TryFindFlownOrbitAt(committed[i], exitUT, out OrbitSegment orbit))
                        body = orbit.bodyName;
                if (!IsAtHome(body) || !GoesOnAlone(rows, exitUT, longest, LandingWait.MaxGapShare * request.Bodies.Radius(body),
                        request.Tree, committed, request.Bodies))
                    continue;
                foreach (int i in rows)
                    left.Add(committed[i].RecordingId);
            }
            if (left.Count == 0)
                return launch.Reaim;
            // What was flown before a wait docked at a station at home reads its orbits by the live time since the launch
            // (ClimbLeadSeconds), and goes on with that.
            ClimbToStation climb = launch.ReaimSchedule?.MoonLaunch?.Climb;
            var sinceTheLaunch = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; climb != null && i < committed.Count; i++)
                if (committed[i]?.RecordingId != null && left.Contains(committed[i].RecordingId) && climb.IsFlownBefore(committed[i].StartUT))
                    sinceTheLaunch.Add(committed[i].RecordingId);
            plan.GoOnAtHome = new LeftAtHome(left, sinceTheLaunch.Count > 0 ? sinceTheLaunch : null);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: mission='{request.Mission.Name}' left in orbit at {plan.LaunchBody}, " +
                    $"goes on by itself: {left.Count} [{string.Join(", ", left)}]");
            return plan;
        }
    }
}
