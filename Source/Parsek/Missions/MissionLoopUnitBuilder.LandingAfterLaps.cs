using System;
using System.Collections.Generic;
using System.Globalization;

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
        /// not drawn (a looped mission's after its dock with a live station) keeps the run. Pure apart
        /// from the log.
        /// </summary>
        internal static PhasingKnobInput KeepLandingInPlace(
            PhasingKnobInput run, Mission mission, RecordingTree tree, in ConstraintExtraction extraction,
            in StationLockResult stationLock,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo)
        {
            if (run == null)
                return null;
            var landing = new LandingAfterLaps();
            AddMoonStays(landing, run, extraction, windows, committed);
            AddDroppedStages(landing, run, extraction.LaunchBodyName, windows, committed);
            var hidden = new HashSet<int>();
            if (stationLock.State == StationLockState.Locked && stationLock.HaveDock)
                hidden.UnionWith(StationApproachPlanBuilder.CollectAfterDockMembers(
                    tree, stationLock.Dock.BranchPointId, windows, committed, -1,
                    stationLock.RouteFocus, stationLock.Candidate.StationPid, stationLock.Candidate.StationGuid));
            string refusal = ReadLanding(
                landing, run, tree, extraction, windows, committed, bodyInfo, hidden, out bool drawn);
            IReadOnlyList<GhostPlaybackLogic.LoopCut> leftOut = run.StaticCuts;
            if (landing.Wait != null
                && !landing.Resolve(1 - run.RecordedRevs, MissionPeriodicity.MaxExtraLoiterRevs, run.PeriodSeconds,
                    GhostPlaybackLogic.TotalCutLength(leftOut)))
            {
                leftOut = null;
                landing.Resolve(1 - run.RecordedRevs, MissionPeriodicity.MaxExtraLoiterRevs, run.PeriodSeconds, 0.0);
            }
            bool keepsRun = refusal == null || !drawn;
            if (!SuppressLogging && (refusal != null || landing.Wait != null))
                ParsekLog.VerboseRateLimited("Mission", "landing-after-laps|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} landing after its laps: " +
                    (refusal == null
                        ? $"[{landing}] earlierLapsLeftOut={(leftOut?.Count ?? 0).ToString(CultureInfo.InvariantCulture)}"
                        : refusal + (keepsRun ? "; not drawn, laps change as before" : "; every launch flies its recorded laps")),
                    60.0);
            if (!keepsRun)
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

        // The dropped stages that ride a member and come down after the laps begin. A stage cut into several
        // rows is one stage: it goes whole or not at all.
        private static void AddDroppedStages(
            LandingAfterLaps landing, PhasingKnobInput run, string launchBody,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            var stages = new Dictionary<string, DroppedStage>(StringComparer.Ordinal);
            var rows = new List<int>();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || !rec.IsDebris || windows.ContainsKey(i) || !windows.ContainsKey(rec.LoopSyncParentIdx))
                    continue;
                rows.Add(i);
                string key = StageKey(rec, i);
                if (!stages.TryGetValue(key, out DroppedStage stage))
                    stage = new DroppedStage { StartUT = double.PositiveInfinity, ContactUT = double.NaN };
                stage.StartUT = Math.Min(stage.StartUT, rec.StartUT);
                if (TryFindContact(rec, new GhostPlaybackLogic.LoopUnit.MemberWindow(rec.StartUT, rec.EndUT),
                        run, run.RunStartUT, launchBody, out double contactUT, out _)
                    && !(stage.ContactUT <= contactUT))
                {
                    stage.ContactUT = contactUT;
                    stage.Parent = rec.LoopSyncParentIdx;
                }
                stages[key] = stage;
            }
            foreach (int i in rows)
            {
                DroppedStage stage = stages[StageKey(committed[i], i)];
                if (!double.IsNaN(stage.ContactUT))
                    landing.AddDropped(i, stage);
            }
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
        // last whole orbit before it. Null with landing.Wait set, null without it when nothing lands there,
        // else why the wait cannot be read. `drawn` = some such landing is drawn.
        private static string ReadLanding(
            LandingAfterLaps landing, PhasingKnobInput run, RecordingTree tree, in ConstraintExtraction extraction,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo, HashSet<int> hidden, out bool drawn)
        {
            drawn = false;
            string body = null;
            var landers = new List<KeyValuePair<double, int>>(); // contact UT, member
            foreach (var kv in windows)
            {
                Recording rec = committed[kv.Key];
                // A dropped stage follows the ship it fell from; it asks for no wait of its own.
                if (rec == null || rec.IsDebris
                    || !TryFindContact(
                        rec, kv.Value, run, run.RunEndUT, extraction.LaunchBodyName, out double contactUT, out string at))
                    continue;
                if (body != null && body != at)
                    return "it lands at two bodies";
                body = at;
                landers.Add(new KeyValuePair<double, int>(contactUT, kv.Key));
                drawn |= !hidden.Contains(kv.Key);
            }
            if (landers.Count == 0)
                return null;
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
            LandingWait wait = LandingWait.TryBuild(last, bodyInfo.GravParameter(body), bodyInfo.RotationPeriod(body), out problem);
            if (wait == null)
                return problem;
            foreach (double ut in CollectDockEventUTs(tree, shipIds))
                if (ut > last.startUT + 1.0 && ut < landers[0].Key)
                    return "it docks or undocks after its last whole orbit began";
            for (int i = 0; i < extraction.Constraints.Count; i++)
                if (extraction.UT0 + extraction.Constraints[i].PhaseOffsetSeconds > wait.HoldUT)
                    return "it is timed to something after the landing";
            bool coasts = false;
            foreach (int m in members)
            {
                Recording rec = committed[m];
                if (rec == null)
                    continue;
                bool ship = shipIds.Contains(rec.RecordingId ?? "");
                if (ship)
                    coasts |= GhostPlaybackLogic.MemberFliesOrbitAt(rec, wait.HoldUT);
                // The other pieces would jump back by the wait when the clock goes on.
                else if (!rec.IsDebris && !hidden.Contains(m)
                    && windows[m].StartUT < wait.HoldUT - 1.0 && windows[m].EndUT > wait.HoldUT + 1.0)
                    return "another ship of the mission flies on beside it";
            }
            if (!coasts)
                return "the last whole orbit is not on rails";
            foreach (int m in members)
            {
                Recording rec = committed[m];
                if (rec != null && (shipIds.Contains(rec.RecordingId ?? "") || windows[m].StartUT >= wait.HoldUT - 1.0))
                    landing.Add(m, new GroundStretch
                    {
                        FromUT = wait.HoldUT + 0.5 * LandingWait.HoldBeforeEndSeconds,
                        ToUT = double.PositiveInfinity,
                        TurnsConics = true,
                    });
            }
            landing.Wait = wait;
            return null;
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
