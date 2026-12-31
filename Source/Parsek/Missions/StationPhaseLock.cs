using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Step 3 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.2): the
    // TIMING. When a looped mission meets a vessel outside it and the live station still passes
    // the recorded meeting point (StationOrbitClass.Match), the mission's VesselOrbital
    // constraint is locked to the live station: it carries the live phase bias, the admissible
    // tolerance (owner decision Q1), and the schedule takes no launch that misses the station's
    // tolerance (the other constraints keep their bounded-best). A
    // mission whose only evidence of the station is a Dock branch point (an Absolute approach, a
    // route whose window ends at the dock, an old recording) gets the same constraint from the
    // branch point. A mission that meets two or more different vessels outside it leaves the
    // unit exactly as before. A station that does not match leaves the extraction untouched
    // here: a supply route is then held (StationLoopCancel). A loop is handed its station as its flight
    // knows it (StationsAsFlown). Pure over its inputs and one read through IStationGeometrySource.

    /// <summary>What the station lock did with one loop-unit build.</summary>
    internal enum StationLockState
    {
        /// <summary>No live geometry source (a test fake, the Missions-window extraction): nothing
        /// read, nothing changed.</summary>
        NotEvaluated,
        /// <summary>The mission meets no vessel outside it.</summary>
        NoStation,
        /// <summary>The recorded meeting point did not resolve.</summary>
        NoMeetingPoint,
        /// <summary>The live station does not match (Gone / NotAnOrbit / OtherBody / Moved):
        /// a route's backing mission keeps its unit and the Logistics read side holds the
        /// route's runs and hides its ghost (step 7). A loop reads its station as recorded then
        /// (<see cref="StationsAsFlown"/>) and comes here only when that has no orbit either.</summary>
        NotMatched,
        /// <summary>The station matches but no constraint can carry it (the mission's extraction
        /// rejected it, no launch body, or it orbits a body the mission does not transit).</summary>
        NoConstraint,
        /// <summary>The mission meets two or more different vessels outside it (two foreign
        /// dock targets, or a dock target other than the relative section's station): nothing
        /// is locked and the extraction is left as today's (its own relative-section rule
        /// already decided). No live read.</summary>
        MultipleStations,
        /// <summary>The constraint is locked to the live station.</summary>
        Locked
    }

    /// <summary>The outcome of <see cref="StationPhaseLock.Apply"/>.</summary>
    internal struct StationLockResult
    {
        public StationLockState State;
        public bool HaveCandidate;
        public StationMeetingCandidate Candidate;
        public bool HaveMeeting;
        public StationMeetingPoint Meeting;
        public StationOrbitMatchResult Match;
        /// <summary>True when the read ran (the match numbers are meaningful).</summary>
        public bool LiveRead;
        /// <summary>When the live station was read, 0 when that is not known: the clock of a build that
        /// is handed none.</summary>
        public double ReadUT;
        /// <summary>The station was read as recorded, not live (<see cref="StationLiveOrbit.AsRecorded"/>).</summary>
        public bool AsRecorded;
        /// <summary>True when the locked constraint was added from the Dock branch point (the
        /// extraction emitted none), or, in route focus (<see cref="RouteFocus"/>), when the
        /// lock met the destination at its dock rather than on an approach run.</summary>
        public bool DockSourced;
        /// <summary>The chaser's lead stretch before the meeting instant (seconds, capped at one
        /// station period and at the docking member's own window,
        /// <see cref="StationPhaseLock.ClipLeadToCarrierWindow"/>); NaN when none was found.</summary>
        public double LeadSeconds;
        /// <summary>How long before the dock the docking ship came close to the station
        /// (<see cref="StationApproachPlanBuilder.ReadFinalSeconds"/>); 0 when not read.</summary>
        public double FinalSeconds;
        /// <summary>The docking ship's recording starts on its approach run (the same read).</summary>
        public bool HasNoLead;
        /// <summary>The admissible tolerance of the locked constraint; NaN unless Locked.</summary>
        public double ToleranceSeconds;
        /// <summary>The locked bias (seconds); NaN unless Locked.</summary>
        public double BiasSeconds;
        public string Reason;
        /// <summary>The live station's name when the read found it, else null (the station's name in a
        /// route's hold message, <c>StationLoopCancel</c>).</summary>
        public string StationName;
        /// <summary>True when the build was focused on a supply route's destination station
        /// (<see cref="StationLockFocus"/>): only that station was a candidate.</summary>
        public bool RouteFocus;
        /// <summary>Route focus only: the foreign Dock branch points in the windows with another
        /// station (the origin's, a middle stop's), logged and ignored instead of making the
        /// state <see cref="StationLockState.MultipleStations"/>.</summary>
        public int IgnoredDockCount;
        /// <summary>Loops only: docks with bases on the ground left out of the choice, so the one
        /// station in space is locked.</summary>
        public int BasesLeftOut;
        /// <summary>Route focus only: true when <see cref="Dock"/> holds the dock the reading
        /// chose by the route's dock UT (lock plan gap 9): the destination's, or on the reading of
        /// a later dock (<see cref="StationOriginLock.ReadDock"/>) that one.</summary>
        public bool HaveDock;
        /// <summary>Route focus only: the destination dock the lock chose (its branch point id,
        /// carrier and UT), in the tree or out of it. The station approach plan docks there
        /// (<see cref="StationApproachPlanBuilder.TryBuild"/>), never at the first foreign dock
        /// with the station, which may be another visit or not exist for an in-tree dock.</summary>
        public StationMeetingCandidate Dock;
    }

    /// <summary>
    /// The supply route destination a loop-unit build is focused on (todo ROUTES-FINISH-1-0-6
    /// C3, docs/dev/plans/plan-route-destination-lock.md 4.2 and 4.3): the station the route is
    /// locked to and the recorded dock with it that is the meeting. With a focus the extraction
    /// counts only that station as the mission's rendezvous and the station lock picks that dock
    /// by its UT, in or out of the tree; <see cref="None"/> keeps today's rules for every other
    /// mission. A trip hands out its stations in this shape
    /// (<see cref="MissionTrip.LockFocus"/>). Pure value.
    /// </summary>
    internal struct StationLockFocus
    {
        public uint StationPid;
        public string StationGuid;
        public double DockUT;

        /// <summary>No focus: today's rules.</summary>
        internal static StationLockFocus None => default(StationLockFocus);

        /// <summary>True when a station and a finite dock UT are named.</summary>
        public bool IsSet => StationPid != 0 && !double.IsNaN(DockUT) && !double.IsInfinity(DockUT);

        /// <summary>The focus for a log line: <c>pid=&lt;p&gt; dockUT=&lt;t&gt;</c>. Pure.</summary>
        internal string Describe()
        {
            return "pid=" + StationPid.ToString(CultureInfo.InvariantCulture) +
                " dockUT=" + DockUT.ToString("F2", CultureInfo.InvariantCulture);
        }
    }

    internal static class StationPhaseLock
    {
        internal const string Tag = "MissionPeriodicity";

        private const double LeadGapToleranceSeconds = 1.0;

        /// <summary>
        /// Locks the mission's station constraint to the live station, or adds one from a foreign
        /// Dock branch point, when the live station matches the recorded meeting point. With a
        /// <paramref name="focus"/> (a supply route's destination) the candidate is that station
        /// alone, met at the dock the focus names (<see cref="StationMeetingDiagnostic.TryFindFocusedStation"/>),
        /// other stations' docks are ignored instead of making the state MultipleStations, and a
        /// locked emitted constraint's phase offset moves to the meeting instant. Mutates
        /// <paramref name="extraction"/> only when Locked (the VesselOrbital constraint's bias /
        /// lock / tolerance set, or a dock-sourced VesselOrbital appended); every other state,
        /// MultipleStations included, leaves it untouched. Reads the live station at most once
        /// through <paramref name="source"/>.
        /// </summary>
        internal static StationLockResult Apply(
            ref ConstraintExtraction extraction,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows,
            IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo,
            IStationGeometrySource source,
            StationLockFocus focus = default(StationLockFocus),
            bool leavesOutBases = true)
        {
            var result = new StationLockResult
            {
                State = StationLockState.NotEvaluated,
                LeadSeconds = double.NaN,
                ToleranceSeconds = double.NaN,
                BiasSeconds = double.NaN,
            };
            if (source == null || tree == null || timingWindows == null || committed == null
                || extraction.Constraints == null)
                return result;

            int emittedIdx = FindVesselOrbitalIndex(extraction.Constraints);
            uint emittedPid = emittedIdx >= 0 ? extraction.Constraints[emittedIdx].AnchorVesselPid : 0;

            StationMeetingCandidate candidate;
            // The docks the lead clip reads its carrier from: every foreign dock today, the one
            // destination dock the focus chose in route mode.
            List<StationMeetingCandidate> docks;
            if (focus.IsSet)
            {
                // A supply route's destination (C3): only that station is a candidate, met at the
                // dock the route names by its UT, in the tree or out of it. Other stations' docks
                // are counted and ignored, never MultipleStations.
                result.RouteFocus = true;
                bool found = StationMeetingDiagnostic.TryFindFocusedStation(
                    tree, timingWindows, committed, focus,
                    out candidate, out StationMeetingCandidate destinationDock,
                    out int ignoredDocks, out string notFound);
                result.IgnoredDockCount = ignoredDocks;
                if (!found)
                {
                    result.State = StationLockState.NoStation;
                    result.Reason = notFound;
                    return result;
                }
                result.HaveCandidate = true;
                result.Candidate = candidate;
                result.HaveDock = true;
                result.Dock = destinationDock;
                docks = new List<StationMeetingCandidate> { destinationDock };
            }
            else
            {
                if (!StationMeetingDiagnostic.TryFindStation(tree, timingWindows, committed, emittedPid,
                        out candidate))
                {
                    result.State = StationLockState.NoStation;
                    return result;
                }
                docks = StationMeetingDiagnostic.FindForeignDocks(tree, timingWindows, committed);
                // A base on the ground is no station to choose between: the one in space is the lock's.
                if (leavesOutBases)
                {
                    int bases = docks.RemoveAll(d => StationLoopCancel.IsGroundMeeting(d));
                    if (bases > 0 && docks.Count == 0 && candidate.Origin == StationMeetingOrigin.DockBranchPoint)
                    {
                        // Only bases: the candidate stays the read the log names, and it never matches.
                        docks.Add(candidate);
                    }
                    else if (bases > 0)
                    {
                        result.BasesLeftOut = bases;
                        if (candidate.Origin == StationMeetingOrigin.DockBranchPoint)
                            candidate = docks[0];
                    }
                }
                result.HaveCandidate = true;
                result.Candidate = candidate;

                // Two or more different vessels outside the mission (every foreign dock must name the
                // candidate's vessel): no lock to either, and the extraction stays today's. Today's
                // extraction sees no Dock branch point, so rejecting here would turn a mission that
                // phase-locks today into a free loop whatever the live stations do; its own
                // relative-section multi-rendezvous rule has already run.
                for (int i = 0; i < docks.Count; i++)
                {
                    if (IsSameStation(candidate.StationPid, candidate.StationGuid, docks[i]))
                        continue;
                    result.State = StationLockState.MultipleStations;
                    result.Reason = "the mission meets two different vessels (station pid=" +
                        candidate.StationPid.ToString(CultureInfo.InvariantCulture) + " and dock target pid=" +
                        docks[i].StationPid.ToString(CultureInfo.InvariantCulture) + "); no lock";
                    return result;
                }
            }

            result.HaveMeeting = StationMeetingDiagnostic.TryReadMeetingPoint(
                candidate, tree, timingWindows, committed, source, out StationMeetingPoint meeting);
            if (!result.HaveMeeting)
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = "meeting point unresolved";
                return result;
            }
            result.Meeting = meeting;
            (source as StationsAsFlown)?.JudgeBy(candidate, meeting);

            StationLiveOrbit live = source.ReadStationOrbit(candidate.StationPid, candidate.StationGuid);
            StationOrbitMatchResult match = StationOrbitMatch.Classify(meeting, candidate.StationGuid, live);
            result.LiveRead = true;
            result.ReadUT = live.ReadUT;
            result.AsRecorded = live.AsRecorded;
            result.Match = match;
            result.StationName = live.Found ? live.VesselName : null;
            if (match.Class != StationOrbitClass.Match)
            {
                result.State = StationLockState.NotMatched;
                result.Reason = match.Reason;
                return result;
            }

            double period = emittedIdx >= 0
                ? extraction.Constraints[emittedIdx].PeriodSeconds
                : match.PeriodSeconds;
            result.LeadSeconds = ClipLeadToCarrierWindow(
                ComputeLeadSeconds(
                    timingWindows, committed, candidate.StationPid, candidate.StationGuid,
                    meeting.BodyName, meeting.UT, period),
                meeting.UT, candidate, docks, timingWindows, committed);
            double tolerance = MissionPeriodicity.ComputeStationToleranceSeconds(period, result.LeadSeconds);
            int dockIndex = docks.FindIndex(d => IsSameStation(candidate.StationPid, candidate.StationGuid, d));
            if (dockIndex >= 0)
                result.FinalSeconds = StationApproachPlanBuilder.ReadFinalSeconds(
                    docks[dockIndex], timingWindows, committed, out result.HasNoLead);

            if (emittedIdx >= 0)
            {
                PhaseConstraint c = extraction.Constraints[emittedIdx];
                // Route focus: the constraint's phase reference is the lock's meeting instant (the
                // destination dock, or the start of the approach run that reaches it), not the
                // earliest anchored instant, which for a destination the tree met earlier is the
                // undock minutes before the dock (plan 4.3, review P1). The extraction's focus
                // already made the emitted constraint the destination's.
                if (focus.IsSet && !double.IsNaN(extraction.UT0))
                    c.PhaseOffsetSeconds = candidate.UT - extraction.UT0;
                c.LivePhaseBiasSeconds = match.BiasSeconds;
                c.StationLocked = true;
                c.StationToleranceSeconds = tolerance;
                c.StationFinalSeconds = result.FinalSeconds;
                c.StationHasNoLead = result.HasNoLead;
                extraction.Constraints[emittedIdx] = c;
                // In route focus the lock's source is where it met the station: the dock when the
                // carrier has no foreign-anchored approach run to it.
                if (focus.IsSet)
                    result.DockSourced = candidate.Origin == StationMeetingOrigin.DockBranchPoint;
            }
            else
            {
                // The dock source: today's extraction saw no station. Same rules as the relative
                // source's emission (a rejected rendezvous stays rejected; the station must orbit
                // the launch body or a body the mission enters).
                if (extraction.Support == Support.UnsupportedRendezvous)
                    return NoConstraint(result, "the mission's rendezvous was rejected (" +
                        (extraction.UnsupportedReason ?? "?") + ")");
                if (string.IsNullOrEmpty(extraction.LaunchBodyName) || double.IsNaN(extraction.UT0))
                    return NoConstraint(result, "no launch body to phase against");
                string stationBody = live.Elements.bodyName;
                if (!MissionPeriodicity.FliesRoundBody(extraction.Constraints, extraction.LaunchBodyName, stationBody, bodyInfo))
                    return NoConstraint(result, "station orbits '" + (stationBody ?? "?") +
                        "', which the mission does not enter");
                double dockPeriod = match.PeriodSeconds;
                if (bodyInfo != null
                    && bodyInfo.TryGetVesselOrbit(candidate.StationPid, candidate.StationGuid,
                        out double livePeriod, out string _)
                    && !double.IsNaN(livePeriod) && livePeriod > 0.0)
                    dockPeriod = livePeriod;
                period = dockPeriod;
                tolerance = MissionPeriodicity.ComputeStationToleranceSeconds(period, result.LeadSeconds);
                extraction.Constraints.Add(new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital,
                    BodyName = stationBody,
                    PeriodSeconds = period,
                    PhaseOffsetSeconds = candidate.UT - extraction.UT0,
                    RelativeToParent = false,
                    AnchorVesselPid = candidate.StationPid,
                    LivePhaseBiasSeconds = match.BiasSeconds,
                    StationLocked = true,
                    StationToleranceSeconds = tolerance,
                    StationFinalSeconds = result.FinalSeconds,
                    StationHasNoLead = result.HasNoLead,
                });
                result.DockSourced = true;
            }

            result.State = StationLockState.Locked;
            result.ToleranceSeconds = tolerance;
            result.BiasSeconds = match.BiasSeconds;
            return result;
        }

        private static StationLockResult NoConstraint(StationLockResult result, string reason)
        {
            result.State = StationLockState.NoConstraint;
            result.Reason = reason;
            return result;
        }

        private static int FindVesselOrbitalIndex(List<PhaseConstraint> constraints)
        {
            for (int i = 0; i < constraints.Count; i++)
                if (constraints[i].Kind == ConstraintKind.VesselOrbital)
                    return i;
            return -1;
        }

        // One station: the same pid whose guids do not conclusively differ, or two guids joined
        // by an identity link row (an undock re-keys the station piece it leaves behind), the
        // extraction's own anchor merge rule (MissionPeriodicity.IsSameAnchorIdentity).
        internal static bool IsSameStation(uint pid, string guid, in StationMeetingCandidate dock)
        {
            return MissionPeriodicity.IsSameAnchorIdentity(pid, guid, dock.StationPid, dock.StationGuid);
        }

        /// <summary>
        /// The lead stretch the docking ship's own skew can use: <paramref name="leadSeconds"/>
        /// cut at the start of the docking member's window (the parent of the first foreign dock on
        /// the station, the member the station approach plan skews, StationApproachPlanBuilder),
        /// since the lead may run back over earlier members (the same ship's earlier chain pieces)
        /// that are drawn on their own clock. The schedule's tolerance and the approach's ramp
        /// then read the same lead, so the tolerance never admits a leftover the shorter ramp
        /// cannot absorb. A <paramref name="meetingUT"/> outside that window (an earlier pass by an
        /// earlier chain piece, or a piece after the dock) is not the meeting the ship ramps to: the
        /// lead is then cut at the docking member's own one, the plan's (the start of its approach
        /// run, else the dock). Unchanged when there is no such dock, its member has no window, or
        /// its meeting leaves no stretch inside the window. Pure apart from the installed link rule.
        /// </summary>
        internal static double ClipLeadToCarrierWindow(
            double leadSeconds, double meetingUT, in StationMeetingCandidate candidate,
            List<StationMeetingCandidate> docks,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed)
        {
            if (double.IsNaN(leadSeconds) || double.IsNaN(meetingUT) || docks == null
                || windows == null || committed == null)
                return leadSeconds;
            string carrierId = null;
            double dockUT = double.NaN;
            for (int i = 0; i < docks.Count && carrierId == null; i++)
            {
                if (!IsSameStation(candidate.StationPid, candidate.StationGuid, docks[i]))
                    continue;
                carrierId = docks[i].Carrier?.RecordingId;
                dockUT = docks[i].UT;
            }
            if (string.IsNullOrEmpty(carrierId))
                return leadSeconds;
            foreach (var kv in windows)
            {
                if (kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording rec = committed[kv.Key];
                if (rec == null || !string.Equals(rec.RecordingId, carrierId, StringComparison.Ordinal))
                    continue;
                GhostPlaybackLogic.LoopUnit.MemberWindow win = kv.Value;
                double carrierMeetingUT = meetingUT;
                if (meetingUT <= win.StartUT || meetingUT > win.EndUT)
                {
                    double dockedUT = Math.Min(dockUT, win.EndUT);
                    carrierMeetingUT = StationApproachPlanBuilder.FindApproachRun(
                            rec, win, candidate.StationPid, candidate.StationGuid, dockedUT, out int first, out _)
                        ? Math.Max(rec.TrackSections[first].startUT, win.StartUT)
                        : dockedUT;
                }
                double own = carrierMeetingUT - win.StartUT;
                return own > 0.0 && own < leadSeconds ? own : leadSeconds;
            }
            return leadSeconds;
        }

        /// <summary>
        /// The chaser's lead stretch before the meeting instant (plan 2.2): the length of the
        /// contiguous run of included track sections, ending at <paramref name="meetingUT"/>, in
        /// which a mission vessel other than the station flies or coasts in space around
        /// <paramref name="stationBody"/>. The run breaks at an atmospheric, surface or approach
        /// section, at another body, or at a gap over one second. Capped at
        /// <paramref name="capSeconds"/> (one station period). NaN when no such section ends at the
        /// meeting instant. Pure.
        /// </summary>
        internal static double ComputeLeadSeconds(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed,
            uint stationPid,
            string stationGuid,
            string stationBody,
            double meetingUT,
            double capSeconds)
        {
            if (windows == null || committed == null || string.IsNullOrEmpty(stationBody)
                || double.IsNaN(meetingUT))
                return double.NaN;

            var spans = new List<LeadSpan>();
            foreach (var kv in windows)
            {
                if (kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording rec = committed[kv.Key];
                if (rec?.TrackSections == null || rec.IsDebris
                    || !string.IsNullOrEmpty(rec.ParentAnchorRecordingId))
                    continue;
                if (rec.VesselPersistentId == stationPid
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, stationGuid))
                    continue; // the station's own pieces are not the chaser
                GhostPlaybackLogic.LoopUnit.MemberWindow win = kv.Value;
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection sec = rec.TrackSections[i];
                    double start = Math.Max(sec.startUT, win.StartUT);
                    double end = Math.Min(Math.Min(sec.endUT, win.EndUT), meetingUT);
                    if (!(end > start))
                        continue;
                    spans.Add(new LeadSpan
                    {
                        Start = start,
                        End = end,
                        InSpace = IsSpaceSectionOn(rec, sec, stationBody),
                    });
                }
            }
            if (spans.Count == 0)
                return double.NaN;
            spans.Sort((a, b) => b.End.CompareTo(a.End));

            double cursor = meetingUT;
            bool any = false;
            for (int i = 0; i < spans.Count; i++)
            {
                LeadSpan sp = spans[i];
                if (sp.End < cursor - LeadGapToleranceSeconds)
                {
                    // A gap: the run is over unless an already-walked span reaches further back.
                    break;
                }
                if (sp.Start >= cursor)
                    continue; // fully inside the stretch already walked
                if (!sp.InSpace)
                {
                    // Another ship that stands on the ground while this one flies ends nothing.
                    if (spans.Exists(o => o.InSpace && o.Start < cursor && o.End >= cursor - LeadGapToleranceSeconds))
                        continue;
                    break;
                }
                cursor = sp.Start;
                any = true;
                if (!double.IsNaN(capSeconds) && capSeconds > 0.0 && meetingUT - cursor >= capSeconds)
                    return capSeconds;
            }
            if (!any)
                return double.NaN;
            double lead = meetingUT - cursor;
            if (!double.IsNaN(capSeconds) && capSeconds > 0.0 && lead > capSeconds)
                lead = capSeconds;
            return lead;
        }

        private struct LeadSpan
        {
            public double Start;
            public double End;
            public bool InSpace;
        }

        private static bool IsSpaceSectionOn(Recording rec, TrackSection sec, string body)
        {
            switch (sec.environment)
            {
                case SegmentEnvironment.Atmospheric:
                case SegmentEnvironment.SurfaceMobile:
                case SegmentEnvironment.SurfaceStationary:
                case SegmentEnvironment.Approach:
                    return false;
            }
            string sectionBody = null;
            if (sec.checkpoints != null)
            {
                for (int c = 0; c < sec.checkpoints.Count && sectionBody == null; c++)
                    if (!string.IsNullOrEmpty(sec.checkpoints[c].bodyName))
                        sectionBody = sec.checkpoints[c].bodyName;
            }
            if (sectionBody == null)
                sectionBody = MissionPeriodicity.ResolveSectionBody(rec, sec);
            return string.Equals(sectionBody, body, StringComparison.Ordinal);
        }

        /// <summary>The short lock summary appended to the StationMeeting diagnostic line.</summary>
        internal static string FormatLockTokens(in StationLockResult result)
        {
            var ic = CultureInfo.InvariantCulture;
            return " lock=" + result.State.ToString() +
                " lockSource=" + (result.State == StationLockState.Locked
                    ? (result.DockSourced ? "dock" : "relative")
                    : "-") +
                " lead=" + Num(result.LeadSeconds, "F1", ic) + "s" +
                " tolerance=" + Num(result.ToleranceSeconds, "F2", ic) + "s" +
                " final=" + Num(result.FinalSeconds, "F1", ic) + "s" +
                (result.HasNoLead ? " no-lead" : "");
        }

        private static string Num(double v, string format, CultureInfo ic)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                return "n/a";
            return v.ToString(format, ic);
        }
    }

    /// <summary>
    /// What the last loop-unit build of each mission read about its station (todo
    /// LOOPED-DOCK-LIVE-STATION, step 3), so the per-frame rebuild signature can fold in the live
    /// station's class, bias and miss distance without re-deriving the meeting point. Only gates
    /// cache invalidation: a stale entry can at worst cost one extra rebuild, never a wrong unit.
    /// Keyed by mission id. The classification of an on-rails station is cached on its exact
    /// elements (they do not change on rails), so a packed station costs one read per frame; a
    /// loaded station's elements carry physics noise every frame, so it is classified again at
    /// most once per <see cref="LoadedReclassifySeconds"/> of its orbit epoch (or every
    /// <see cref="LoadedReclassifyCalls"/> calls). A token that did not change is returned as the
    /// same string, so an unchanged frame allocates nothing here.
    /// </summary>
    internal static class StationLockMemo
    {
        /// <summary>Orbit-epoch seconds between two classifications of a LOADED station.</summary>
        internal const double LoadedReclassifySeconds = 1.0;
        /// <summary>Calls between two classifications of a loaded station whose epoch is stuck.</summary>
        internal const int LoadedReclassifyCalls = 60;

        private sealed class Entry
        {
            public uint Pid;
            public string Guid;
            public bool HaveMeeting;
            public StationMeetingPoint Meeting;
            public string PidText;
            public string NoMeetingToken;
            public string GoneToken;
            public bool HaveCachedToken;
            public bool CachedPacked;
            public OrbitSegment CachedElements;
            public string CachedGuid;
            public string CachedToken;
            public StationOrbitClass CachedClass;
            public long CachedMiss100;
            public double CachedBias10;
            // The orbit the last build read on rails, and how often a new one replaced it.
            public bool HaveOnRails;
            public OrbitSegment OnRails;
            public int OrbitChanges;
            public double CachedClassifyEpoch;
            public int CallsSinceClassify;
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>Records what one build of <paramref name="missionId"/> read; forgets the
        /// mission when it met no station.</summary>
        internal static void Remember(string missionId, in StationLockResult result)
        {
            if (string.IsNullOrEmpty(missionId))
                return;
            if (result.State == StationLockState.NotEvaluated)
                return;
            if (!result.HaveCandidate)
            {
                byMission.Remove(missionId);
                return;
            }
            if (byMission.TryGetValue(missionId, out Entry existing)
                && existing.Pid == result.Candidate.StationPid
                && string.Equals(existing.Guid, result.Candidate.StationGuid, StringComparison.Ordinal)
                && existing.HaveMeeting == result.HaveMeeting
                && (!result.HaveMeeting || SameMeeting(existing.Meeting, result.Meeting)))
                return; // unchanged: keep the cached token
            byMission[missionId] = new Entry
            {
                Pid = result.Candidate.StationPid,
                Guid = result.Candidate.StationGuid,
                HaveMeeting = result.HaveMeeting,
                Meeting = result.Meeting,
                PidText = result.Candidate.StationPid.ToString(CultureInfo.InvariantCulture),
            };
        }

        private sealed class Flown
        {
            // The entries of the stations the loop met, one per meeting judged.
            public readonly List<string> Keys = new List<string>();
            public StationsAsFlown Source;
        }

        private static readonly Dictionary<string, Flown> flownByMission =
            new Dictionary<string, Flown>(StringComparer.Ordinal);

        /// <summary>Records the meetings one build of a loop judged its real stations by
        /// (<see cref="StationsAsFlown.Remember"/>), in place of the last build's.</summary>
        internal static void RememberFlown(string missionId, List<StationLockResult> judged, StationsAsFlown source)
        {
            if (string.IsNullOrEmpty(missionId))
                return;
            if (!flownByMission.TryGetValue(missionId, out Flown flown))
                flownByMission[missionId] = flown = new Flown();
            flown.Source = source;
            List<string> keys = flown.Keys;
            for (int i = judged.Count; i < keys.Count; i++)
                byMission.Remove(keys[i]);
            if (keys.Count > judged.Count)
                keys.RemoveRange(judged.Count, keys.Count - judged.Count);
            for (int i = 0; i < judged.Count; i++)
            {
                if (i == keys.Count)
                    keys.Add(missionId + "|flown" + i.ToString(CultureInfo.InvariantCulture));
                Remember(keys[i], judged[i]);
            }
        }

        /// <summary>Records every dock one build of a supply route past other planets read, in place of the last
        /// build's: its launches hang on all of them.</summary>
        internal static void RememberDocks(string missionId, List<StationLockResult> docks)
        {
            if (!string.IsNullOrEmpty(missionId))
                RememberFlown(DocksKey(missionId), docks, null);
        }

        private static string DocksKey(string missionId) => missionId + "|docks";

        /// <summary>Appends the token of each of those docks; nothing for a route without them.</summary>
        internal static void AppendDocks(System.Text.StringBuilder sb, string missionId, IStationGeometrySource source)
        {
            if (string.IsNullOrEmpty(missionId) || !flownByMission.TryGetValue(DocksKey(missionId), out Flown read) || read.Keys.Count == 0)
                return;
            sb.Append("@DK:");
            foreach (string key in read.Keys)
                sb.Append(SignatureToken(key, source)).Append(',');
        }

        /// <summary>Appends the rebuild token of a loop's stations: each one's own while it is where the
        /// recordings left it, and <c>pid=R</c> while it is not, wherever it went: the loop is then built from
        /// the recording alone.</summary>
        internal static void AppendFlown(System.Text.StringBuilder sb, string missionId, IStationGeometrySource source)
        {
            if (missionId == null || !flownByMission.TryGetValue(missionId, out Flown flown))
                return;
            List<string> keys = flown.Keys;
            for (int i = 0; i < keys.Count; i++)
                if (InPlace(keys[i], source, out string token))
                    sb.Append(token).Append(',');
                else
                    sb.Append(byMission[keys[i]].PidText).Append("=R,");
        }

        /// <summary>Whether the loop reads this station as recorded, by the last build's meetings and the real
        /// station now. False for a vessel it does not meet in orbit.</summary>
        internal static bool IsReadAsRecorded(string missionId, uint pid, string guid, IStationGeometrySource source)
        {
            if (missionId == null || source == null || !flownByMission.TryGetValue(missionId, out Flown flown))
                return false;
            List<string> keys = flown.Keys;
            for (int i = 0; i < keys.Count; i++)
                if (MissionPeriodicity.IsSameAnchorIdentity(byMission[keys[i]].Pid, byMission[keys[i]].Guid, pid, guid)
                    && !InPlace(keys[i], source, out _))
                    return true;
            return false;
        }

        /// <summary>The stations as the last build of a loop knew them, for a reader that shows what the loop
        /// is timed by; null before its first build.</summary>
        internal static IBodyInfo FlownSource(string missionId)
            => missionId != null && flownByMission.TryGetValue(missionId, out Flown flown) ? flown.Source : null;

        private static bool InPlace(string key, IStationGeometrySource source, out string token)
        {
            token = SignatureToken(key, source);
            Entry e = byMission[key];
            return !ReferenceEquals(token, e.GoneToken) && e.CachedClass == StationOrbitClass.Match;
        }

        /// <summary>The key of the station a supply route goes up to from the ground before it leaves for another
        /// planet. Pure.</summary>
        internal static string FirstKey(string missionId) => (missionId ?? "") + "|first";

        /// <summary>The key of the start station of a supply route where its ship docks with it again. Pure.</summary>
        internal static string ReturnKey(string missionId) => (missionId ?? "") + "|return";

        /// <summary>The token of what is kept under such a key, after its name; nothing for a route without one.</summary>
        internal static string OwnSignatureToken(string name, string key, IStationGeometrySource source)
        {
            string token = SignatureToken(key, source);
            return token == "-" ? string.Empty : name + token;
        }

        /// <summary>Drops what is kept under a key, for a station the mission no longer reads. False when
        /// there was nothing.</summary>
        internal static bool Forget(string missionId)
            => !string.IsNullOrEmpty(missionId) && byMission.Remove(missionId);

        /// <summary>
        /// The signature token for one mission: <c>-</c> before its first build or when it meets
        /// no station; else the station pid and <c>nm</c> (no meeting point), <c>G</c> (no live
        /// vessel), or the class (<see cref="StationOrbitClass"/>), then <c>@</c> the bias in steps
        /// of 0.1 s for a matching station, as last read on rails (a loaded station's bias carries physics
        /// noise, <see cref="TokenBias"/>) and <c>#n</c> when the station came back on rails on another orbit
        /// (<see cref="SameOrbit"/>: a push changes the period and the plane, which the plan holds too, with hardly any
        /// change of the bias), then, for any class but Match, <c>~</c> the miss distance in
        /// whole 100 m (<see cref="RoundMissTo100m"/>; <c>-</c> when it did not propagate). The
        /// class decides a route's hold and which station a loop flies to, and the miss the route's
        /// standing reason, so a change of class, or of the miss while not Match, rebuilds the unit; a Match token stays the same
        /// for as long as the reading stays Match.
        /// </summary>
        internal static string SignatureToken(string missionId, IStationGeometrySource source)
        {
            if (source == null || string.IsNullOrEmpty(missionId)
                || !byMission.TryGetValue(missionId, out Entry e))
                return "-";
            if (e.PidText == null)
                e.PidText = e.Pid.ToString(CultureInfo.InvariantCulture);
            if (!e.HaveMeeting)
                return e.NoMeetingToken ?? (e.NoMeetingToken = e.PidText + "=nm");
            StationLiveOrbit live = source.ReadStationOrbit(e.Pid, e.Guid);
            if (!live.Found)
                return e.GoneToken ?? (e.GoneToken = e.PidText + "=G");
            if (e.HaveCachedToken
                && e.CachedPacked == live.Packed
                && string.Equals(e.CachedGuid, live.LaunchGuid, StringComparison.Ordinal)
                && (live.Packed
                    ? SameElements(e.CachedElements, live.Elements)
                    : IsLoadedReadingFresh(e, live.Elements)))
            {
                e.CallsSinceClassify++;
                return e.CachedToken;
            }

            StationOrbitMatchResult match = StationOrbitMatch.Classify(e.Meeting, e.Guid, live);
            // The miss decides only a non-Match class (step 6: a Moved station's standing reason
            // names it). A Match token leaves it out, so a loaded station's physics noise across a
            // 100 m rounding boundary does not rebuild the unit (and restart a live approach,
            // SetLoopUnits -> ResetStationApproachRuntime) while the reading stays Match.
            long miss100 = match.Class == StationOrbitClass.Match
                ? MatchTokenMiss
                : RoundMissTo100m(match.MissDistanceMeters);
            double bias10 = match.Class == StationOrbitClass.Match
                ? TokenBias(match.BiasSeconds, live.Packed,
                    e.HaveCachedToken && e.CachedClass == StationOrbitClass.Match ? e.CachedBias10 : double.NaN)
                : double.NaN;
            bool pushed = false;
            if (live.Packed && match.Class == StationOrbitClass.Match)
            {
                pushed = e.HaveOnRails && !SameOrbit(e.OnRails, live.Elements, live.BodyGravParameter);
                if (pushed)
                    e.OrbitChanges++;
                if (pushed || !e.HaveOnRails)
                    e.OnRails = live.Elements;
                e.HaveOnRails = true;
            }
            bool sameToken = e.HaveCachedToken && !pushed
                && e.CachedClass == match.Class
                && e.CachedMiss100 == miss100
                && (e.CachedBias10 == bias10 || (double.IsNaN(e.CachedBias10) && double.IsNaN(bias10)));
            if (!sameToken)
            {
                string token = e.PidText + "=" + match.Class.ToString();
                if (!double.IsNaN(bias10))
                    token += "@" + bias10.ToString("F1", CultureInfo.InvariantCulture);
                if (e.OrbitChanges > 0)
                    token += "#" + e.OrbitChanges.ToString(CultureInfo.InvariantCulture);
                if (match.Class != StationOrbitClass.Match)
                    token += miss100 >= 0 ? "~" + miss100.ToString(CultureInfo.InvariantCulture) : "~-";
                e.CachedToken = token;
                e.CachedClass = match.Class;
                e.CachedMiss100 = miss100;
                e.CachedBias10 = bias10;
            }
            e.HaveCachedToken = true;
            e.CachedPacked = live.Packed;
            e.CachedElements = live.Elements;
            e.CachedGuid = live.LaunchGuid;
            e.CachedClassifyEpoch = live.Elements.epoch;
            e.CallsSinceClassify = 0;
            return e.CachedToken;
        }

        /// <summary>
        /// The bias a Match token carries: the last one read on rails while the station is loaded, and also once it is on
        /// rails again as long as it reads within <see cref="BiasStepSeconds"/> of that. So a station that only loads or goes
        /// back on rails, as at every start and end of warp beside it, does not have the whole plan of its loops made again
        /// in one frame (todo LOOPED-FLIGHTS-LONG-FRAMES). NaN before the first reading on rails. Pure.
        /// </summary>
        internal static double TokenBias(double biasSeconds, bool packed, double lastOnRails)
        {
            if (!packed || Math.Abs(biasSeconds - lastOnRails) < BiasStepSeconds)
                return lastOnRails;
            return Math.Round(biasSeconds / BiasStepSeconds) * BiasStepSeconds;
        }

        /// <summary>The step of the bias in the token.</summary>
        internal const double BiasStepSeconds = 0.1;

        /// <summary>What the period may change by (seconds), and the plane and shape of the orbit (metres at its distance), and
        /// still be the same orbit. A station that only loads and goes back on rails keeps both far closer (under 0.01 s and
        /// 0.1 m in the test flights of 2026-12-27 to 29); a push of 1 mm/s along a low orbit, or 3 cm/s across it, does not. A
        /// launch 100 laps ahead is then planned within half a second.</summary>
        internal const double SamePeriodSeconds = 0.002;
        internal const double SameShapeMeters = 10.0;

        /// <summary>Is the station still on the orbit its loops were planned with? Where on it the station is, is the bias's
        /// to say (<see cref="TokenBias"/>). False for one that does not propagate. Pure.</summary>
        internal static bool SameOrbit(in OrbitSegment a, in OrbitSegment b, double gravParameter)
        {
            if (SameElements(a, b))
                return true;
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(a, gravParameter, out var was)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(b, gravParameter, out var now))
                return false;
            Shape(was, a.epoch, gravParameter, out Vector3d planeWas, out Vector3d shapeWas);
            Shape(now, b.epoch, gravParameter, out Vector3d planeNow, out Vector3d shapeNow);
            return Math.Abs(was.Period - now.Period) < SamePeriodSeconds
                && (planeWas - planeNow).magnitude * was.SemiMajorAxis < SameShapeMeters
                && (shapeWas - shapeNow).magnitude * was.SemiMajorAxis < SameShapeMeters;
        }

        // The direction the orbit goes round about, and its eccentricity vector.
        private static void Shape(in BallisticExtrapolator.TwoBodyOrbit orbit, double ut, double gravParameter, out Vector3d plane, out Vector3d shape)
        {
            orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            Vector3d h = Vector3d.Cross(p, v);
            plane = h.normalized;
            shape = Vector3d.Cross(v, h) / gravParameter - p.normalized;
        }

        // The cached miss of a Match token: never a RoundMissTo100m result, so a class change
        // to or from Match always differs.
        private const long MatchTokenMiss = long.MinValue;

        /// <summary>The miss distance in whole 100 m (half away from zero); -1 when it is not a
        /// finite non-negative distance (the orbit did not propagate). The signature token and
        /// the loop cancel (<c>StationLoopCancel</c>) read the same rounding. Pure.</summary>
        internal static long RoundMissTo100m(double missMeters)
        {
            if (double.IsNaN(missMeters) || double.IsInfinity(missMeters) || missMeters < 0.0)
                return -1;
            return (long)Math.Round(missMeters / 100.0, MidpointRounding.AwayFromZero);
        }

        // A loaded station's elements move with physics noise every frame: its last reading
        // stands while the orbit epoch advanced less than LoadedReclassifySeconds (the loaded
        // orbit's epoch is the current UT), the body is the same and it was read fewer than
        // LoadedReclassifyCalls times since.
        private static bool IsLoadedReadingFresh(Entry e, in OrbitSegment elements)
        {
            if (e.CallsSinceClassify >= LoadedReclassifyCalls)
                return false;
            if (!string.Equals(e.CachedElements.bodyName, elements.bodyName, StringComparison.Ordinal))
                return false;
            double age = elements.epoch - e.CachedClassifyEpoch;
            return age >= 0.0 && age < LoadedReclassifySeconds;
        }

        internal static void ResetForTesting()
        {
            flownByMission.Clear();
            byMission.Clear();
        }

        internal static bool SameMeeting(in StationMeetingPoint a, in StationMeetingPoint b)
        {
            return a.UT == b.UT
                && string.Equals(a.BodyName, b.BodyName, StringComparison.Ordinal)
                && Same(a.Inertial, b.Inertial)
                && a.HasVelocity == b.HasVelocity
                && (!a.HasVelocity || Same(a.InertialVelocity, b.InertialVelocity))
                && a.HasSettledVelocity == b.HasSettledVelocity
                && (!a.HasSettledVelocity || Same(a.SettledVelocity, b.SettledVelocity))
                && a.HasLeft == b.HasLeft
                && (!a.HasLeft || (a.LeftUT == b.LeftUT && a.LeftAlone == b.LeftAlone
                    && Same(a.LeftInertial, b.LeftInertial) && Same(a.LeftVelocity, b.LeftVelocity)))
                && Equals(a.Reach, b.Reach);
        }

        // To the bit: Vector3d's own equality lets small differences pass.
        private static bool Same(Vector3d a, Vector3d b) => a.x == b.x && a.y == b.y && a.z == b.z;

        private static bool SameElements(in OrbitSegment a, in OrbitSegment b)
        {
            return string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)
                && a.semiMajorAxis == b.semiMajorAxis
                && a.eccentricity == b.eccentricity
                && a.inclination == b.inclination
                && a.longitudeOfAscendingNode == b.longitudeOfAscendingNode
                && a.argumentOfPeriapsis == b.argumentOfPeriapsis
                && a.meanAnomalyAtEpoch == b.meanAnomalyAtEpoch
                && a.epoch == b.epoch;
        }
    }
}
