using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight from the ground by a low, round orbit to a station round the same body, which goes round that
    // orbit until the station is in place (LowOrbitLaunch).
    internal static partial class MissionLoopUnitBuilder
    {
        // A low orbit cut into pieces by a warp or a scene change goes on within this share of its size.
        private const double SameLowOrbitShare = 0.005;

        /// <summary>
        /// Times a flight from the ground to a station by a longer or shorter stay in the low orbit it was
        /// flown by (owner ruling 2026-12-24). It is for a station that seldom passes the launch site as
        /// recorded: a high, a stretched or a tilted one. A launch without the longer orbit
        /// (<see cref="TimeByStationOverhead"/>, else the windows) stays wherever it is there as soon, within
        /// one lap of the low orbit on the average. A refusal's reason is on one rate-limited line.
        /// </summary>
        internal static string TimeByLowOrbit(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!request.Settings.TurnsGroundLaunch)
                return LaunchRefusals.GroundLaunchNotTurned;
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            Mission mission = request.Mission;
            bool keepsChain = request.Settings.CountsFromItsAnchor || request.Settings.KeepsLaunchChain;
            string refusal, reason;
            if (!request.Settings.CountsFromItsAnchor && keepsChain && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                LowOrbitLaunch low = ReadLowOrbitLaunch(request, out PhaseConstraint station, out refusal, out reason);
                if (low != null)
                {
                    if (TimeByTurnedGrid(request, launch, station, low, null, default, " by a longer low orbit", keepsChain))
                        return null;
                    refusal = LaunchRefusals.NoSchedule;
                    reason = "the schedule did not build";
                }
            }
            if (!SuppressLogging && refusal != LaunchRefusals.NotGroundToOneStation)
                ParsekLog.VerboseRateLimited("Mission", "low-orbit-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} stays in its low orbit " +
                    $"as recorded: {reason}", 10.0);
            return refusal;
        }

        /// <summary>The launches of such a flight, or null with <paramref name="refusal"/> and its
        /// <paramref name="reason"/> in words. Pure apart from the station read.</summary>
        internal static LowOrbitLaunch ReadLowOrbitLaunch(
            in LaunchPlanRequest request, out PhaseConstraint station, out string refusal, out string reason)
        {
            var source = request.Bodies as IStationGeometrySource;
            ConstraintExtraction extraction = request.Extraction;
            StationLockResult stationLock = request.StationLock;
            StationOverhead overhead = ReadStationOverhead(
                extraction, stationLock, request.Committed, request.MemberIndices, request.LeavesDockedTimeOut,
                source, out station, out refusal, out reason);
            if (overhead == null && refusal != LaunchRefusals.NoPassOverTheSite && refusal != LaunchRefusals.RarerThanWaiting)
                return null;
            if (StationNextLock.FocusFor(request.Mission, request.Trip).IsSet)
            {
                refusal = LaunchRefusals.FliesOnToAnotherStation;
                reason = "the flight goes on to another station";
                return null;
            }
            int ship = ShipThatDocks(request);
            BodyOrbitLimits? limits = OrbitLimitsOf(request.Bodies, extraction.LaunchBodyName);
            refusal = LaunchRefusals.NoLowOrbit;
            reason = "no recorded low, round orbit before the station";
            if (ship < 0 || !limits.HasValue)
                return null;
            List<OrbitSegment> line = GatherSelfLineSegments(
                request.Committed, request.MemberIndices, ship, out _, out HashSet<string> shipIds);
            if (!TryFindLowOrbit(line, stationLock.Meeting.UT, limits.Value, out OrbitSegment lowOrbit))
                return null;
            foreach (double ut in CollectDockEventUTs(request.Tree, shipIds))
                if (ut > lowOrbit.startUT - 1.0 && ut < stationLock.Meeting.UT - 1.0)
                {
                    reason = "it docks or undocks between its low orbit and the station";
                    return null;
                }
            double rotation = source.BodyRotationOf(extraction.LaunchBodyName)?.RotationPeriod ?? double.NaN;
            LowOrbitLaunch low = LowOrbitLaunch.TryBuild(
                lowOrbit, stationLock.Meeting,
                source.ReadStationOrbit(stationLock.Candidate.StationPid, stationLock.Candidate.StationGuid),
                rotation, stationLock.BiasSeconds, stationLock.LeadSeconds, out reason);
            if (low == null || !ReadWhoFliesAlong(low, request, shipIds, out refusal, out reason))
                return null;

            // What the flight waits for on the average without it.
            double without = overhead?.MeanDelaySeconds() ?? StationOverhead.UnturnedMeanDelaySeconds(
                rotation, station.PeriodSeconds, stationLock.ToleranceSeconds, stationLock.BiasSeconds);
            double with = low.MeanDelaySeconds();
            if (with + low.LapSeconds < without)
                return low;
            var ic = CultureInfo.InvariantCulture;
            refusal = LaunchRefusals.NoSooner;
            reason = $"the station is met as soon without a longer low orbit [{low}] " +
                $"delay={with.ToString("F0", ic)}s without={without.ToString("F0", ic)}s";
            return null;
        }

        // The member that flies to the dock the launches are timed to; the unit's first one when the dock is
        // not among them.
        private static int ShipThatDocks(in LaunchPlanRequest request)
        {
            Recording carrier = request.StationLock.Candidate.OwnerIsStation ? null : request.StationLock.Candidate.Carrier;
            for (int i = 0; i < request.MemberIndices.Count; i++)
                if (carrier != null && ReferenceEquals(request.Committed[request.MemberIndices[i]], carrier))
                    return request.MemberIndices[i];
            return request.MemberIndices.Count > 0 ? request.MemberIndices[0] : -1;
        }

        /// <summary>
        /// The first round orbit of the ship before <paramref name="meetingUT"/> that it can stay in for
        /// longer, as its last recorded piece: the wait is at its end, when the stages dropped on the way up
        /// are down again. Pure.
        /// </summary>
        internal static bool TryFindLowOrbit(
            List<OrbitSegment> line, double meetingUT, in BodyOrbitLimits limits, out OrbitSegment low)
        {
            low = default;
            bool found = false;
            for (int i = 0; i < line.Count && line[i].endUT < meetingUT; i++)
            {
                OrbitSegment seg = line[i];
                bool round = seg.bodyName == limits.BodyName && LowOrbitLaunch.IsRoundEnough(seg, limits);
                if (!found && round)
                {
                    low = seg;
                    found = true;
                }
                else if (found && round && Math.Abs(seg.semiMajorAxis - low.semiMajorAxis) <= SameLowOrbitShare * low.semiMajorAxis)
                    low = seg;
                else if (found)
                    break;
            }
            return found && low.endUT - low.startUT > 1.0;
        }

        // What everything else of the mission does while the ship waits: a ship on the ground stands there, a
        // stage still on its way is left out by a launch that waits, any other ship in orbit forbids the wait.
        // A landing after the station waits too, in the last orbit before it (LandingAfterLaps).
        private static bool ReadWhoFliesAlong(
            LowOrbitLaunch low, in LaunchPlanRequest request, HashSet<string> shipIds, out string refusal, out string reason)
        {
            IReadOnlyList<Recording> committed = request.Committed;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows = request.MemberWindowByIndex;
            string body = request.Extraction.LaunchBodyName;
            var hidden = new HashSet<int>();
            LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(
                request.StationLock, request.Tree, windows, committed, out _);
            if (approach != null)
                hidden.UnionWith(approach.HiddenAfterDockMembers);

            var run = new PhasingKnobInput { RunStartUT = low.HoldUT, RunEndUT = request.StationLock.Meeting.UT, BodyName = body };
            var others = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in windows.Keys)
                if (committed[m] != null && !committed[m].IsDebris && !shipIds.Contains(committed[m].RecordingId ?? ""))
                    AddRow(others, committed[m], m);
            refusal = LaunchRefusals.AnotherShipBeside;
            foreach (List<int> rows in others.Values)
            {
                bool before = false, after = false, drawn = false, down = false;
                foreach (int m in rows)
                {
                    before |= windows[m].StartUT < low.HoldUT - 1.0;
                    after |= windows[m].EndUT > low.HoldUT + 1.0;
                    drawn |= !hidden.Contains(m);
                    down |= TryFindContact(committed[m], windows[m], run, low.HoldUT, body, out double contactUT, out _)
                        && contactUT < run.RunEndUT;
                }
                if (after && StandsOnTheGround(rows, low.HoldUT, committed))
                {
                    foreach (int m in rows)
                        low.AddStands(m);
                    continue;
                }
                if (drawn && ((before && after) || down))
                {
                    reason = "another ship of the mission flies on beside its low orbit";
                    return false;
                }
            }

            var landing = new LandingAfterLaps();
            string problem = ReadLanding(
                landing, run, request.Tree, request.Extraction, windows, committed, request.Bodies, hidden);
            if (problem != null)
            {
                refusal = LaunchRefusals.LandingNotBack;
                reason = problem;
                return false;
            }
            AddDroppedStages(landing, run, body, request.Tree, windows, committed, request.Bodies);
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && committed[i].IsDebris && !windows.ContainsKey(i)
                    && windows.ContainsKey(committed[i].LoopSyncParentIdx)
                    && committed[i].StartUT < low.HoldUT && committed[i].EndUT > low.HoldUT)
                    low.AddCrossing(i);
            foreach (int m in windows.Keys)
                if (landing.Stands(m))
                    low.AddStands(m);
                else if (landing.Wait != null && landing.PlaysOn(committed[m]?.RecordingId))
                    low.AddStaysUp(m);
            low.Landing = landing.IsEmpty ? null : landing;
            refusal = reason = null;
            return true;
        }
    }
}
