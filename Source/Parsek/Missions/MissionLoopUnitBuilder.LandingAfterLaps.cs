using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // What a flight does with the ground after the laps its launches change (LandingAfterLaps).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// <paramref name="run"/> with what the flight after it does with the ground: the stays at a moon
        /// and, for a flight that comes down where the laps count, the wait in its last orbit. The laps
        /// left out of every launch are kept only while the recorded number of laps still lands in place.
        /// Null, with one line naming why, when a landing cannot be brought back: every launch then flies
        /// its recorded laps, so the landing place is back whenever the launch site is. A landing that is
        /// not drawn (the docked pair's, whose place the live station takes) keeps the run. Pure apart
        /// from the log.
        /// </summary>
        internal static PhasingKnobInput KeepLandingInPlace(
            PhasingKnobInput run, Mission mission, RecordingTree tree, in ConstraintExtraction extraction,
            in StationLockResult stationLock,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, bool knowsLoneStands = false)
        {
            if (run == null)
                return null;
            var landing = new LandingAfterLaps();
            AddMoonStays(landing, run, extraction, windows, committed);
            var hidden = new HashSet<int>();
            LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(stationLock, tree, windows, committed, out _);
            if (approach != null && !approach.AsRecorded)
                hidden.UnionWith(approach.HiddenAfterDockMembers);
            string refusal = ReadLanding(
                landing, run, tree, extraction, windows, committed, bodyInfo, hidden, knowsLoneStands);
            IReadOnlyList<GhostPlaybackLogic.LoopCut> leftOut = run.StaticCuts;
            if (landing.Wait != null
                && !landing.Resolve(1 - run.RecordedRevs, MissionPeriodicity.MaxExtraLoiterRevs, run.PeriodSeconds,
                    GhostPlaybackLogic.TotalCutLength(leftOut)))
            {
                leftOut = null;
                landing.Resolve(1 - run.RecordedRevs, MissionPeriodicity.MaxExtraLoiterRevs, run.PeriodSeconds, 0.0);
            }
            if (landing.Wait != null && !(leftOut?.Count > 0) && !landing.LandsWithChangedLaps())
                refusal = "no changed number of laps brings its place back within "
                    + LandingWait.TurnsLookedThrough.ToString(CultureInfo.InvariantCulture) + " turns of the body, flying the way it was flown";
            AddDroppedStages(landing, run, extraction.LaunchBodyName, tree, windows, committed, bodyInfo);
            if (!SuppressLogging && (refusal != null || landing.Wait != null))
                ParsekLog.VerboseRateLimited("Mission", "landing-after-laps|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} landing after its laps: " +
                    (refusal == null
                        ? $"[{landing}] earlierLapsLeftOut={(leftOut?.Count ?? 0).ToString(CultureInfo.InvariantCulture)}"
                        : refusal + "; every launch flies its recorded laps"),
                    60.0);
            if (refusal != null)
                return null;
            if (landing.IsEmpty)
                return run;
            return new PhasingKnobInput
            {
                RunStartUT = run.RunStartUT,
                RunEndUT = run.RunEndUT,
                PeriodSeconds = run.PeriodSeconds,
                RecordedRevs = run.RecordedRevs,
                StaticCuts = leftOut,
                SpanSeconds = run.SpanSeconds,
                BodyName = run.BodyName,
                Landing = landing,
            };
        }

        /// <summary>What a flight from the ground, or a loop from a station in orbit, does with the ground after the stations it waits for: a landing there waits in
        /// its last orbit as one after changed laps does. Null, with one line naming why, for a flight with no landing or
        /// one that cannot wait: it is flown as recorded.</summary>
        private static LandingAfterLaps ReadLandingAfterTheStations(in LaunchPlanRequest request)
        {
            if (!request.Settings.LandsAfterItsStations)
                return null;
            // From its launch on the ground goes on under a run that leaves a station.
            var run = new PhasingKnobInput
            {
                RunStartUT = request.OriginRead ? request.OriginLock.Candidate.UT : request.StationLock.Meeting.UT, RunEndUT = request.StationLock.Meeting.UT, BodyName = request.Extraction.LaunchBodyName,
            };
            var landing = new LandingAfterLaps();
            string refusal = ReadLanding(
                landing, run, request.Tree, request.Extraction, request.MemberWindowByIndex, request.Committed, request.Bodies,
                HiddenAtTheStation(request), request.Settings.KnowsLoneStands, request.Limits);
            if (refusal == null && landing.Wait != null)
                AddDroppedStages(
                    landing, run, run.BodyName, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies);
            if (!SuppressLogging && (refusal != null || landing.Wait != null))
                ParsekLog.VerboseRateLimited("Mission", "landing-after-stations|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree?.Id ?? "?"} landing after its stations: " +
                    (refusal == null ? $"[{landing}]" : refusal + "; it comes down where the recorded waits put it"), 60.0);
            return refusal == null && landing.Wait != null ? landing : null;
        }

        // The dropped stages that ride a member and come down after the laps begin or fly on beside the
        // ship's wait. A stage cut into several rows is one stage: it goes whole or not at all.
        private static void AddDroppedStages(
            LandingAfterLaps landing, PhasingKnobInput run, string launchBody, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo)
        {
            var stages = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && committed[i].IsDebris && !windows.ContainsKey(i)
                    && windows.ContainsKey(committed[i].LoopSyncParentIdx))
                    AddRow(stages, committed[i], i);
            foreach (List<int> rows in stages.Values)
            {
                var stage = new DroppedStage
                {
                    Parent = committed[rows[0]].LoopSyncParentIdx,
                    StartUT = double.PositiveInfinity, ContactUT = double.NaN, EndUT = double.NegativeInfinity,
                };
                foreach (int i in rows)
                {
                    Recording rec = committed[i];
                    stage.StartUT = Math.Min(stage.StartUT, rec.StartUT);
                    stage.EndUT = Math.Max(stage.EndUT, rec.EndUT);
                    if (TryFindContact(rec, new GhostPlaybackLogic.LoopUnit.MemberWindow(rec.StartUT, rec.EndUT),
                            run, run.RunStartUT, launchBody, out double contactUT, out _)
                        && !(stage.ContactUT <= contactUT))
                    {
                        stage.ContactUT = contactUT;
                        stage.Parent = rec.LoopSyncParentIdx;
                    }
                }
                bool besideTheWait = landing.Wait != null
                    && stage.StartUT < landing.Wait.HoldUT && stage.EndUT > landing.Wait.HoldUT + 1.0;
                bool comesDown = !double.IsNaN(stage.ContactUT);
                bool playsOn = besideTheWait && !comesDown
                    && GoesOnAlone(rows, landing.Wait.HoldUT, landing.Wait.LongestNeeded(), landing.Wait.MaxGapMeters, tree, committed, bodyInfo);
                foreach (int i in rows)
                    if (playsOn)
                        landing.AddPlaysOn(committed[i].RecordingId);
                    else if (comesDown || besideTheWait)
                        landing.AddDropped(i, stage);
            }
        }

        // One vessel's rows, however often its recording was cut.
        private static void AddRow(Dictionary<string, List<int>> vessels, Recording rec, int index)
        {
            string key = StageKey(rec, index);
            if (!vessels.TryGetValue(key, out List<int> rows))
                vessels[key] = rows = new List<int>();
            rows.Add(index);
        }

        /// <summary>
        /// True when the vessel recorded in <paramref name="rows"/> only goes round one orbit from the ship's
        /// wait to its own end, and nothing meets it, leaves it or breaks off it there. Such a vessel needs no place at any time: it can go on by itself while the ship waits. Pure.
        /// </summary>
        private static bool GoesOnAlone(
            List<int> rows, double holdUT, double longestWait, double maxGapMeters, RecordingTree tree,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (int i in rows)
                ids.Add(committed[i].RecordingId ?? "");
            for (int i = 0; i < (tree?.BranchPoints?.Count ?? 0); i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && bp.UT > holdUT
                    && (ids.Overlaps(bp.ParentRecordingIds) || ids.Overlaps(bp.ChildRecordingIds)))
                    return false;
            }
            return GoesRoundOneOrbit(rows, holdUT, longestWait, maxGapMeters, committed, bodyInfo);
        }

        // Whether the vessel is on the ground from `fromUT` on. With `knowsLoneStands` a landed one that was left alone, which
        // keeps one place and has no sections while nobody is near, is (LaunchSettings.KnowsLoneStands).
        private static bool StandsOnTheGround(List<int> rows, double fromUT, IReadOnlyList<Recording> committed, bool knowsLoneStands)
        {
            foreach (int i in rows)
            {
                Recording rec = committed[i];
                if (rec.EndUT <= fromUT)
                    continue;
                double at = Math.Max(rec.StartUT, fromUT), from = at;
                bool keepsItsPlace = knowsLoneStands && rec.SurfacePos.HasValue
                    && !(rec.OrbitSegments?.Exists(o => o.endUT > from) ?? false);
                for (int s = 0; s < (rec.TrackSections?.Count ?? 0); s++)
                {
                    TrackSection sec = rec.TrackSections[s];
                    if (sec.endUT <= at)
                        continue;
                    if ((sec.startUT > at + 1.0 && !keepsItsPlace) || (sec.environment != SegmentEnvironment.SurfaceStationary
                            && sec.environment != SegmentEnvironment.SurfaceMobile))
                        return false;
                    at = sec.endUT;
                }
                if (at < rec.EndUT - 1.0 && !keepsItsPlace)
                    return false;
            }
            return true;
        }

        private static bool GoesRoundOneOrbit(
            List<int> rows, double holdUT, double longestWait, double maxGapMeters, IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo)
        {
            OrbitSegment first = default;
            bool found = false;
            foreach (int i in rows)
                found = found || GhostPlaybackLogic.TryFindFlownOrbitAt(committed[i], holdUT, out first);
            if (!found || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    first, bodyInfo.GravParameter(first.bodyName), out TwoBodyOrbit orbit))
                return false;
            foreach (int i in rows)
            {
                // Every instant of it reads a recorded orbit, and the same one: its lead runs along that.
                double at = Math.Max(committed[i].StartUT, holdUT);
                double end = committed[i].EndUT - 1.0;
                while (at < end)
                {
                    if (!GhostPlaybackLogic.TryFindFlownOrbitAt(committed[i], at, out OrbitSegment seg))
                    {
                        // The seam between two pieces belongs to neither.
                        at += 1.0;
                        if (!GhostPlaybackLogic.TryFindFlownOrbitAt(committed[i], at, out seg))
                            return false;
                    }
                    if (seg.bodyName != first.bodyName || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                            seg, bodyInfo.GravParameter(seg.bodyName), out TwoBodyOrbit piece))
                        return false;
                    foreach (double ut in new[] { at, at + longestWait })
                    {
                        piece.GetStateAtUT(ut, out Vector3d there, out _);
                        orbit.GetStateAtUT(ut, out Vector3d expected, out _);
                        if (!((there - expected).magnitude <= maxGapMeters))
                            return false;
                    }
                    at = Math.Max(seg.endUT, at + 1.0);
                }
            }
            return true;
        }

        private static string StageKey(Recording rec, int index)
            => !string.IsNullOrEmpty(rec.ChainId) ? rec.ChainId + "/" + rec.ChainBranch.ToString(CultureInfo.InvariantCulture)
                : "#" + index.ToString(CultureInfo.InvariantCulture);

        // A stay at another body than the launch body that begins after the run: the launch is timed so that
        // the body is back where the recording had it with the changed laps counted, so nothing there turns.
        private static void AddMoonStays(
            LandingAfterLaps landing, PhasingKnobInput run, in ConstraintExtraction extraction,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            string launchBody = extraction.LaunchBodyName;
            bool leaves = false;
            for (int i = 0; i < extraction.Constraints.Count; i++)
                leaves |= extraction.Constraints[i].Kind == ConstraintKind.Orbital;
            if (!leaves || string.IsNullOrEmpty(launchBody))
                return;
            foreach (var kv in windows)
            {
                double from = double.NaN;
                foreach (KeyValuePair<double, string> at in BodiesAlong(committed[kv.Key]))
                {
                    bool away = at.Value != launchBody;
                    if (away && double.IsNaN(from))
                        from = at.Key;
                    else if (!away && !double.IsNaN(from))
                    {
                        AddMoonStay(landing, kv.Key, from, at.Key, run);
                        from = double.NaN;
                    }
                }
                if (!double.IsNaN(from))
                    AddMoonStay(landing, kv.Key, from, double.PositiveInfinity, run);
            }
        }

        private static void AddMoonStay(LandingAfterLaps landing, int member, double from, double to, PhasingKnobInput run)
        {
            if (from >= run.RunEndUT - 1e-6)
                landing.Add(member, new GroundStretch { FromUT = from, ToUT = to });
        }

        // The recorded instants with the body the recording is at, in order.
        private static List<KeyValuePair<double, string>> BodiesAlong(Recording rec)
        {
            var at = new List<KeyValuePair<double, string>>();
            for (int i = 0; i < (rec?.Points?.Count ?? 0); i++)
                if (!string.IsNullOrEmpty(rec.Points[i].bodyName))
                    at.Add(new KeyValuePair<double, string>(rec.Points[i].ut, rec.Points[i].bodyName));
            for (int i = 0; i < (rec?.OrbitSegments?.Count ?? 0); i++)
                if (!string.IsNullOrEmpty(rec.OrbitSegments[i].bodyName))
                    at.Add(new KeyValuePair<double, string>(rec.OrbitSegments[i].startUT, rec.OrbitSegments[i].bodyName));
            at.Sort((a, b) => a.Key.CompareTo(b.Key));
            return at;
        }

        // Finds the landing on the launch body, or on the body the run goes round, after the run, and the
        // last whole orbit before it. Null with landing.Wait set, null without it when no landing is drawn
        // there, else why the wait cannot be read. `settledWith`: the speeds of a launch whose laps its stations settle.
        private static string ReadLanding(
            LandingAfterLaps landing, PhasingKnobInput run, RecordingTree tree, in ConstraintExtraction extraction,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo, HashSet<int> hidden, bool knowsLoneStands, SpeedLimits? settledWith = null)
        {
            string body = null;
            bool drawn = false, twoBodies = false;
            var landers = new List<KeyValuePair<double, int>>(); // contact UT, member
            foreach (var kv in windows)
            {
                Recording rec = committed[kv.Key];
                // A dropped stage follows the ship it fell from; it asks for no wait of its own.
                if (rec == null || rec.IsDebris
                    || !TryFindContact(
                        rec, kv.Value, run, run.RunEndUT, extraction.LaunchBodyName, out double contactUT, out string at))
                    continue;
                twoBodies |= body != null && body != at;
                body = at;
                landers.Add(new KeyValuePair<double, int>(contactUT, kv.Key));
                drawn |= !hidden.Contains(kv.Key);
            }
            if (!drawn)
                return null;
            if (twoBodies)
                return "it lands at two bodies";
            landers.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));

            BodyOrbitLimits? limits = OrbitLimitsOf(bodyInfo, body);
            if (!limits.HasValue)
                return "the body's facts could not be read";
            var members = new List<int>(windows.Keys);
            List<OrbitSegment> line = GatherSelfLineSegments(
                committed, members, landers[0].Value, out _, out HashSet<string> shipIds);
            if (!TryFindLastWholeOrbit(line, body, run.RunEndUT, landers[0].Key, limits.Value, out OrbitSegment last))
                return "no whole orbit between the laps and the way down";
            string problem;
            LandingWait wait = LandingWait.TryBuild(last, bodyInfo.GravParameter(body), bodyInfo.RotationPeriod(body), out problem,
                settledWith.HasValue ? LandingWait.TurnsOfASettledLaunch : LandingWait.TurnsLookedThrough);
            if (wait == null)
                return problem;
            if (settledWith.HasValue)
                wait.WayDown = WayDownAfter(wait, committed[landers[0].Value].VesselPersistentId, members, committed, tree, bodyInfo, settledWith.Value);
            foreach (double ut in CollectDockEventUTs(tree, shipIds))
                if (ut > last.startUT + 1.0 && ut < landers[0].Key)
                    return "it docks or undocks after its last whole orbit began";
                // The station there is where the time says, not where the ground is.
                else if (ut >= landers[0].Key && ShipIsUpAt(ut, shipIds, windows, committed))
                    return "it docks or undocks in orbit after the landing";
            for (int i = 0; i < extraction.Constraints.Count; i++)
                if (extraction.UT0 + extraction.Constraints[i].PhaseOffsetSeconds > wait.HoldUT)
                    return "it is timed to something after the landing";
            bool coasts = false;
            var others = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in members)
            {
                Recording rec = committed[m];
                if (rec == null)
                    continue;
                bool ship = shipIds.Contains(rec.RecordingId ?? "");
                if (ship)
                    coasts |= GhostPlaybackLogic.MemberFliesOrbitAt(rec, wait.HoldUT);
                else if (!rec.IsDebris)
                    AddRow(others, rec, m);
            }
            // Another ship would jump back by the wait when the clock goes on, unless it can play on.
            wait = NoLongerThanBeside(wait, others.Values, windows, run, hidden, tree, committed, bodyInfo, knowsLoneStands);
            var beside = new HashSet<int>();
            foreach (List<int> rows in others.Values)
            {
                // One the live station stands for goes on alone when it can, and forbids nothing when not.
                if (!IsThereAt(wait.HoldUT, rows, windows, hidden, out bool drawnBeside))
                    continue;
                bool stands = StandsOnTheGround(rows, run.RunStartUT, committed, knowsLoneStands);
                bool goesOn = stands || GoesOnAlone(rows, wait.HoldUT, wait.LongestNeeded(), wait.MaxGapMeters, tree, committed, bodyInfo);
                if (!goesOn && drawnBeside)
                    return "another ship of the mission flies on beside it";
                if (!goesOn)
                    continue;
                beside.UnionWith(rows);
                foreach (int m in rows)
                    if (stands)
                        landing.AddStands(m);
                    else
                        landing.AddPlaysOn(committed[m].RecordingId);
            }
            if (!coasts)
                return "the last whole orbit is not on rails";
            foreach (int m in members)
            {
                Recording rec = committed[m];
                if (rec != null && !beside.Contains(m)
                    && (shipIds.Contains(rec.RecordingId ?? "") || windows[m].StartUT >= wait.HoldUT - 1.0))
                    landing.Add(m, new GroundStretch
                    {
                        FromUT = wait.HoldUT + LandingAfterLaps.StretchFromHoldSeconds,
                        ToUT = double.PositiveInfinity,
                        TurnsConics = true,
                    });
            }
            landing.Wait = wait;
            landing.Lander = committed[landers[0].Value].VesselPersistentId;
            return null;
        }

        // Whether the vessel of these rows flies on both sides of `ut`, and whether any of it is drawn.
        private static bool IsThereAt(
            double ut, List<int> rows, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            HashSet<int> hidden, out bool drawn)
        {
            bool before = false, after = false;
            drawn = false;
            foreach (int m in rows)
            {
                before |= windows[m].StartUT < ut - 1.0;
                after |= windows[m].EndUT > ut + 1.0;
                drawn |= !hidden.Contains(m);
            }
            return before && after;
        }

        // The wait as long as launches need it, and beside another ship no longer than that one goes on round the orbit
        // it was recorded on: its pieces differ a little, and that adds up with every lap. A wait of less than one
        // pass is none, and the caller then refuses.
        private static LandingWait NoLongerThanBeside(
            LandingWait wait, IEnumerable<List<int>> others,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, PhasingKnobInput run, HashSet<int> hidden,
            RecordingTree tree, IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, bool knowsLoneStands)
        {
            foreach (List<int> rows in others)
            {
                if (!IsThereAt(wait.HoldUT, rows, windows, hidden, out bool drawn) || !drawn
                    || StandsOnTheGround(rows, run.RunStartUT, committed, knowsLoneStands))
                    continue;
                double longest = wait.LongestNeeded();
                while (longest > wait.BetweenPasses
                    && !GoesOnAlone(rows, wait.HoldUT, longest, wait.MaxGapMeters, tree, committed, bodyInfo))
                    longest *= 0.5;
                wait = wait.NoLongerThan(Math.Max(longest, wait.BetweenPasses));
            }
            return wait;
        }

        // True when a drawn piece of the ship is off the ground at `ut`.
        private static bool ShipIsUpAt(
            double ut, HashSet<string> shipIds,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            foreach (var kv in windows)
            {
                Recording rec = committed[kv.Key];
                if (rec == null || !shipIds.Contains(rec.RecordingId ?? "")
                    || ut < kv.Value.StartUT - 1.0 || ut > kv.Value.EndUT + 1.0)
                    continue;
                int s = rec.TrackSections != null ? TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut) : -1;
                if (s < 0 || (rec.TrackSections[s].environment != SegmentEnvironment.SurfaceStationary
                        && rec.TrackSections[s].environment != SegmentEnvironment.SurfaceMobile))
                    return true;
            }
            return false;
        }

        // Where a piece is on the ground after `afterUT`, at the launch body or the one the run goes round:
        // its first stretch on the surface, else its end there (landed, or crashed out of the air).
        private static bool TryFindContact(
            Recording rec, in GhostPlaybackLogic.LoopUnit.MemberWindow window, PhasingKnobInput run, double afterUT,
            string launchBody, out double contactUT, out string body)
        {
            contactUT = double.NaN;
            body = null;
            bool lastLow = false;
            for (int i = 0; i < (rec.TrackSections?.Count ?? 0); i++)
            {
                TrackSection sec = rec.TrackSections[i];
                if (sec.startUT > window.EndUT || sec.endUT < window.StartUT)
                    continue;
                bool ground = sec.environment == SegmentEnvironment.SurfaceMobile
                    || sec.environment == SegmentEnvironment.SurfaceStationary;
                lastLow = ground || sec.environment == SegmentEnvironment.Atmospheric
                    || sec.environment == SegmentEnvironment.Approach;
                if (!ground || sec.startUT < afterUT)
                    continue;
                body = MissionPeriodicity.ResolveSectionBody(rec, sec);
                contactUT = Math.Max(sec.startUT, window.StartUT);
                if (body == launchBody || body == run.BodyName)
                    return true;
            }
            TerminalState? end = rec.TerminalStateValue;
            if (window.EndUT < rec.EndUT - 1.0 || rec.EndUT <= afterUT)
                return false;
            List<OrbitSegment> orbits = rec.OrbitSegments;
            bool falls = orbits != null && orbits.Count > 0 && orbits[orbits.Count - 1].isPredicted;
            if (end != TerminalState.Landed && end != TerminalState.Splashed
                && !(end == TerminalState.Destroyed && (lastLow || falls)))
                return false;
            List<KeyValuePair<double, string>> at = BodiesAlong(rec);
            body = at.Count > 0 ? at[at.Count - 1].Value : null;
            contactUT = rec.EndUT;
            return body != null && (body == launchBody || body == run.BodyName);
        }

        // The last recorded orbit that can be flown whole before the ship comes down, with nothing at
        // another body after it.
        private static bool TryFindLastWholeOrbit(
            List<OrbitSegment> line, string body, double runEndUT, double contactUT, in BodyOrbitLimits limits,
            out OrbitSegment last)
        {
            last = default;
            for (int i = line.Count - 1; i >= 0; i--)
            {
                OrbitSegment seg = line[i];
                if (seg.isPredicted || seg.startUT >= contactUT)
                    continue;
                if (seg.bodyName != body || seg.endUT <= runEndUT + 1.0)
                    return false;
                if (StationLadderCoast.JudgeWholeOrbit(limits, seg.semiMajorAxis, seg.eccentricity) != DirectCoastRefusal.None)
                    continue;
                last = seg;
                return true;
            }
            return false;
        }
    }
}
