using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Step 6 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.5): the
    // INVALIDATION. A looped mission that meets one station outside it (a Dock branch point to a
    // foreign vessel, or a station-relative section behind its VesselOrbital constraint) loops only
    // while the live station still passes the recorded meeting point (StationOrbitMatch.Classify
    // reads Match). Any other reading (Gone, NotAnOrbit, OtherBody, Moved past the orbit-scaled
    // limit) cancels the mission's loop: MissionLoopUnitBuilder builds no unit for it, so no ghost of
    // its loop is drawn and nothing is scheduled. The decision is DERIVED from the lock's reading on
    // every build (owner ruling V and Q2): nothing is stored in the save, Mission.LoopPlayback is not
    // touched and no committed row changes; the loop comes back by itself when the station matches
    // again. A route's backing mission keeps its unit: its reading is kept here for the Logistics
    // read side (step 7), which holds the route's runs and hides its ghost while the station does
    // not match, and the unit keeps the route's loop clock consuming its dock crossings as held runs
    // (a cancelled unit would leave them unconsumed and fire a delivery with no ghost on resume).
    // A meeting recorded on the ground (a rover docking with a base) is not an orbiting station: its target
    // reads NotAnOrbit by construction, so the cancel does not apply to it.
    //
    // The player learns it inside the no-new-UI rule: one screen message when a loop stops and one
    // when it resumes (an event that changed something), and the standing reason in the Missions
    // tab's existing next-launch warning hover. Both name the cause (the station moved off the
    // orbit, passes the meeting point at a different speed, orbits another body, is not in a
    // stable orbit, or is gone) and the fix (put it back on that orbit), so the player learns
    // that changing the station the flight was recorded against is what stopped it (owner
    // request 2026-12-12). A supply route held for its station gets the same pair of messages
    // at the route's transition into and out of the hold (ObserveRouteHold, driven by the
    // Logistics route tick, which alone knows whether the station is one of the route's stops).
    // The transition memory below is runtime only and cleared on every scenario load, so the
    // first evaluation after a load only seeds it: a load never posts a message for a state the
    // save already had.

    /// <summary>
    /// The last station reading of a route's backing mission (looped station dock step 7): the
    /// same verdict the loop cancel reads (<see cref="StationLoopCancel.IsCancelled"/>, a meeting
    /// on the ground excluded), kept for the Logistics read side, which maps a non-match onto the
    /// route's existing EndpointLost hold and hides the route's ghost. Runtime only.
    /// </summary>
    internal struct StationLoopReading
    {
        /// <summary>True when the live station does not pass the recorded meeting point.</summary>
        public bool NotMatched;
        /// <summary>The reading's class; <see cref="StationOrbitClass.Match"/> when matched.</summary>
        public StationOrbitClass Class;
        /// <summary>The miss in whole 100 m while not matched; -1 otherwise or unknown.</summary>
        public long Miss100;
        /// <summary>True when the class is Moved by the speed check alone
        /// (<see cref="StationOrbitMatchResult.MovedBySpeed"/>); false when matched.</summary>
        public bool MovedBySpeed;
        public uint StationPid;
        public string StationGuid;
        /// <summary>The station's name (live, else recorded), or null.</summary>
        public string StationName;
    }

    internal static class StationLoopCancel
    {
        internal const string Tag = StationPhaseLock.Tag;

        /// <summary>The id suffix of a route's synthesized backing mission
        /// (<c>RouteBackingMission.BuildMission</c>: "&lt;routeId&gt;-backing"). A player mission's id
        /// is a 32-digit hex guid and never carries it. Pinned by StationLoopCancelTests.</summary>
        internal const string RouteBackingIdSuffix = "-backing";

        /// <summary>Real seconds between two screen messages for one mission: a station whose
        /// reading flickers across the limit (a loaded station's physics noise at the edge) never
        /// posts a message per frame. A message posts at its transition or never: a transition
        /// inside the window is logged as suppressed and counts as announced, so no later build
        /// posts it (scene hosts rebuild only when the signature changes, so a held message
        /// would surface late, on an unrelated rebuild, about something no longer happening).
        /// The transition Info lines are rate-limited over the same window, keyed by mission and
        /// new state, so a flicker logs each state once per window and a real change at once.</summary>
        internal const double MinMessageSpacingSeconds = 10.0;

        internal const float MessageDurationSeconds = 6f;

        internal const string StationFallbackName = "the station";
        internal const string MissionFallbackName = "the mission";

        private sealed class Entry
        {
            public bool Cancelled;
            public StationOrbitClass Class;
            public long Miss100;
            public bool MovedBySpeed;
            public double LastMessageClock = double.NegativeInfinity;
            public string StandingReason;
            // A route hold only: the name of the station the route is held for, so the resumed
            // message names the station that held it (a route can be held for its origin
            // station or a stop's).
            public string HeldStationName;
            // A route hold only: true when the route is held for its origin station, false for a
            // stop's. The hold ends silently (no resumed message) when the reading of THIS kind
            // is gone (RouteStationOrbitGate.ObserveHold).
            public bool HeldForOrigin;
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        // A supply route's station hold memory (ObserveRouteHold), keyed by route id: Cancelled =
        // held for its origin or stop station. Same rules as a mission's: seeded without a message, one message
        // per transition, the spacing per route.
        private static readonly Dictionary<string, Entry> byRoute =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        // The route backing missions' readings (step 7), keyed by backing mission id. Never
        // cancels a unit and never posts a message: the Logistics read side owns the route.
        private static readonly Dictionary<string, StationLoopReading> byRouteBacking =
            new Dictionary<string, StationLoopReading>(StringComparer.Ordinal);

        // The route backing missions' ORIGIN station readings (StationOriginLock: a route that
        // starts docked at an orbital station), keyed by backing mission id. Same rules as
        // byRouteBacking.
        private static readonly Dictionary<string, StationLoopReading> byRouteBackingOrigin =
            new Dictionary<string, StationLoopReading>(StringComparer.Ordinal);

        // The route backing missions' NEXT station readings (StationNextLock: a route that flies on
        // from its destination to one more station), keyed by backing mission id. Same rules as
        // byRouteBacking.
        private static readonly Dictionary<string, StationLoopReading> byRouteBackingNext =
            new Dictionary<string, StationLoopReading>(StringComparer.Ordinal);

        // Bumped every time the readings are cleared. A route keeps its cached loop unit across
        // an in-session load (only a Cold load reloads the routes), so its loop clock compares
        // this with the one it built under and rebuilds (which reads the station again) instead
        // of reusing a unit whose reading the load cleared (fable review E4).
        private static int readingsEpoch;

        /// <summary>Changes every time the station readings are cleared (every load and
        /// <see cref="ResetForTesting"/>); never repeats a value within the process. A cache
        /// whose build reads the station keys on it so a cleared reading is read again.</summary>
        internal static int ReadingsEpoch => readingsEpoch;

        /// <summary>True for a mission the cancel applies to: not null and not a route's backing
        /// mission (the Logistics read side, step 7, owns those: it reads
        /// <see cref="TryGetRouteBackingReading"/>). Pure.</summary>
        internal static bool AppliesTo(Mission mission)
        {
            return mission != null && !IsRouteBackingMissionId(mission.Id);
        }

        internal static bool IsRouteBackingMissionId(string missionId)
        {
            return missionId != null && missionId.EndsWith(RouteBackingIdSuffix, StringComparison.Ordinal);
        }

        /// <summary>
        /// True when the lock found the one station outside the mission, read its meeting point
        /// and the live station does not match it (<see cref="StationLockState.NotMatched"/>):
        /// the loop is cancelled. Every other state (Locked, no station, two stations, no meeting
        /// point, no constraint, not evaluated) is not a cancel. Pure.
        /// </summary>
        internal static bool IsCancelled(in StationLockResult result)
        {
            return result.State == StationLockState.NotMatched
                && result.LiveRead
                && result.Match.Class != StationOrbitClass.Match;
        }

        /// <summary>
        /// True when the recorded meeting happened on the ground: the carrier's track section at
        /// the meeting instant is landed or splashed (a rover docking with a base). Such a target
        /// is not an orbiting station: it reads NotAnOrbit live by construction, so the cancel
        /// never applies to it and the unit is built as before step 6. Pure.
        /// </summary>
        internal static bool IsGroundMeeting(in StationMeetingCandidate candidate)
        {
            if (candidate.Origin == StationMeetingOrigin.RelativeSection)
                return IsSurfaceEnvironment(candidate.Section.environment);
            List<TrackSection> sections = candidate.Carrier != null ? candidate.Carrier.TrackSections : null;
            if (sections == null)
                return false;
            int best = -1;
            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i].startUT <= candidate.UT
                    && (best < 0 || sections[i].startUT >= sections[best].startUT))
                    best = i;
            }
            return best >= 0 && IsSurfaceEnvironment(sections[best].environment);
        }

        /// <summary>True for a dock with a vessel standing on the ground: the ship was landed there, or the
        /// docked stack was, after a landing straight onto the port. Pure.</summary>
        internal static bool IsDockAtBase(StationMeetingCandidate dock)
            => IsGroundMeeting(dock)
                || (dock.DockedStack != null && MissionPeriodicity.StandsAt(dock.DockedStack, dock.DockedStack.StartUT));

        private static bool IsSurfaceEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.SurfaceMobile || env == SegmentEnvironment.SurfaceStationary;
        }

        /// <summary>The miss distance in whole 100 m (half away from zero); -1 when it is not a
        /// finite non-negative distance (the orbit did not propagate). Pure.</summary>
        internal static long RoundMissTo100m(double missMeters)
        {
            return StationLockMemo.RoundMissTo100m(missMeters);
        }

        /// <summary>
        /// True when the mission DOCKED with the station (a foreign Dock branch point names it),
        /// so the words say "docked"; a mission that only met it (a station-relative approach
        /// with no dock) reads "met". Pure.
        /// </summary>
        internal static bool IsDockedMeeting(in StationMeetingCandidate candidate)
        {
            return candidate.Origin == StationMeetingOrigin.DockBranchPoint || candidate.ForeignDockCount > 0;
        }

        // "the orbit <mission> docked with" / "the orbit <mission> met it on".
        private static string RecordedOrbit(string missionName, bool docked)
        {
            return "the orbit " + NameOr(missionName, MissionFallbackName) + (docked ? " docked with" : " met it on");
        }

        // "the point where <mission> docked" / "the point where <mission> met it".
        private static string MeetingPlace(string missionName, bool docked)
        {
            return "the point where " + NameOr(missionName, MissionFallbackName) + (docked ? " docked" : " met it");
        }

        /// <summary>
        /// What changed about the station, in the player's words (the cause half of every stop
        /// message and standing reason): the class, and for Moved whether the speed check alone
        /// moved it. Pure.
        /// </summary>
        internal static string FormatStationCause(
            string stationName, string missionName, StationOrbitClass cls, bool movedBySpeed, bool docked)
        {
            string station = NameOr(stationName, StationFallbackName);
            switch (cls)
            {
                case StationOrbitClass.Gone:
                    return station + " is gone";
                case StationOrbitClass.NotAnOrbit:
                    return station + " is no longer in a stable orbit";
                case StationOrbitClass.OtherBody:
                    return station + " now orbits another body";
                case StationOrbitClass.Moved when movedBySpeed:
                    return station + " now passes " + MeetingPlace(missionName, docked) + " at a different speed";
                default:
                    return station + " was moved off " + RecordedOrbit(missionName, docked);
            }
        }

        // The fix half: what the player does to get the loop back.
        private static string LoopFix(string missionName, StationOrbitClass cls, bool movedBySpeed, bool docked)
        {
            switch (cls)
            {
                case StationOrbitClass.Gone:
                    return NameOr(missionName, MissionFallbackName) + " cannot loop without it";
                case StationOrbitClass.Moved when movedBySpeed:
                    return "put it back on its old orbit to resume";
                case StationOrbitClass.Moved:
                    return "put it back on that orbit to resume";
                default:
                    return "put it back on " + RecordedOrbit(missionName, docked) + " to resume";
            }
        }

        /// <summary>The screen message at the transition to cancelled: the cause and the fix,
        /// e.g. "Loop stopped: Station Alpha was moved off the orbit Loopy docked with. Put it
        /// back on that orbit to resume." (owner's wording, 2026-12-12). Pure.</summary>
        internal static string FormatStoppedMessage(
            string stationName, string missionName, StationOrbitClass cls, bool movedBySpeed, bool docked)
        {
            return "Loop stopped: " + FormatStationCause(stationName, missionName, cls, movedBySpeed, docked)
                + ". " + AsSentence(LoopFix(missionName, cls, movedBySpeed, docked));
        }

        /// <summary>The screen message at the transition back to looping. Pure.</summary>
        internal static string FormatResumedMessage(string stationName, string missionName, bool docked)
        {
            return "Loop resumed: " + NameOr(stationName, StationFallbackName)
                + " is back on " + RecordedOrbit(missionName, docked) + ".";
        }

        /// <summary>
        /// The standing reason the Missions tab's next-launch warning hover carries while the loop
        /// is cancelled: the stop message's words for "the mission" (the hover sits on the
        /// mission's own row, and a player-chosen name would crowd the one-line strip), with how
        /// far the station's path now misses the meeting point when it was moved off the orbit
        /// (a miss known in whole 100 m). Pure.
        /// </summary>
        internal static string FormatStandingReason(
            string stationName, StationOrbitClass cls, long miss100, bool movedBySpeed, bool docked)
        {
            string detail = cls == StationOrbitClass.Moved && !movedBySpeed && miss100 >= 0
                ? " (it now passes " + (miss100 / 10.0).ToString("F1", CultureInfo.InvariantCulture) + " km away)"
                : "";
            return "Loop stopped: " + FormatStationCause(stationName, null, cls, movedBySpeed, docked)
                + detail + ". " + AsSentence(LoopFix(null, cls, movedBySpeed, docked));
        }

        /// <summary>
        /// The screen message when a supply route is held for its station (the transition into
        /// the hold): the route, the cause and the fix, e.g. "Supply route Fuel Run paused:
        /// Station Alpha was moved off the orbit the route was recorded to. Put it back to
        /// resume deliveries." Pure.
        /// </summary>
        internal static string FormatRoutePausedMessage(
            string routeName, string stationName, StationOrbitClass cls, bool movedBySpeed)
        {
            string station = NameOr(stationName, StationFallbackName);
            string cause;
            string fix = "put it back on its recorded orbit to resume deliveries";
            switch (cls)
            {
                case StationOrbitClass.Gone:
                    cause = station + " is gone";
                    fix = "the route cannot deliver without it";
                    break;
                case StationOrbitClass.NotAnOrbit:
                    cause = station + " is no longer in a stable orbit";
                    break;
                case StationOrbitClass.OtherBody:
                    cause = station + " now orbits another body";
                    break;
                case StationOrbitClass.Moved when movedBySpeed:
                    cause = station + " now passes the docking point at a different speed";
                    break;
                default:
                    cause = station + " was moved off the orbit the route was recorded to";
                    fix = "put it back to resume deliveries";
                    break;
            }
            return RouteHead(routeName) + " paused: " + cause + ". " + AsSentence(fix);
        }

        /// <summary>The screen message when a supply route's station hold ends. Pure.</summary>
        internal static string FormatRouteResumedMessage(string routeName, string stationName)
        {
            return RouteHead(routeName) + " resumed: " + NameOr(stationName, StationFallbackName)
                + " is back on its recorded orbit.";
        }

        // The fix half as its own sentence (owner wording 2026-12-12: "Loop stopped: <station> was
        // moved off the orbit <mission> docked with. Put it back on that orbit to resume.").
        private static string AsSentence(string fix)
        {
            if (string.IsNullOrEmpty(fix))
                return "";
            return char.ToUpperInvariant(fix[0]) + fix.Substring(1) + ".";
        }

        private static string RouteHead(string routeName)
        {
            return string.IsNullOrEmpty(routeName) ? "Supply route" : "Supply route " + routeName;
        }

        /// <summary>
        /// The station's name for the messages: the live vessel's when the read found it, else
        /// the name a committed recording of that vessel carries (its pid, a launch guid that does
        /// not conclusively differ, not debris), else null. Pure.
        /// </summary>
        internal static string ResolveStationName(in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (!string.IsNullOrEmpty(result.StationName))
                return result.StationName;
            if (!result.HaveCandidate || committed == null)
                return null;
            uint pid = result.Candidate.StationPid;
            string guid = result.Candidate.StationGuid;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || rec.IsDebris || rec.VesselPersistentId != pid
                    || string.IsNullOrEmpty(rec.VesselName))
                    continue;
                if (VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, guid))
                    continue;
                return rec.VesselName;
            }
            return null;
        }

        /// <summary>
        /// Notes one build's station reading for <paramref name="mission"/> and returns whether
        /// its loop is cancelled (no unit). A mission the cancel does not apply to, a build that
        /// read no station (<see cref="StationLockState.NotEvaluated"/>), and a mission that meets
        /// no station are never cancelled (the last also forgets the mission). The first reading
        /// of a mission after a load (or ever) seeds the memory without a message; a change
        /// of the cancelled state afterwards logs the reason (rate-limited per mission and new
        /// state) and posts one screen message (<see cref="FormatStoppedMessage"/> /
        /// <see cref="FormatResumedMessage"/>) at the transition, at most one per
        /// <see cref="MinMessageSpacingSeconds"/> per mission; a transition the spacing blocks is
        /// logged as suppressed and never posted later. A change of class or rounded miss while
        /// cancelled logs (rate-limited per class) and refreshes the standing reason, without a
        /// message. An unchanged reading allocates nothing.
        /// </summary>
        internal static bool Observe(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated)
                return false;
            if (!AppliesTo(mission))
            {
                // A route's backing mission keeps its unit (the route's loop clock must keep
                // consuming its dock crossings as held runs, so no backlog fires on resume); its
                // reading is kept for the Logistics read side.
                ObserveRouteBacking(mission, result, committed);
                return false;
            }
            if (!result.HaveCandidate)
            {
                if (byMission.Remove(mission.Id))
                    ParsekLog.Verbose(Tag,
                        $"Station loop: mission='{mission.Name}' meets no station any more; transition memory dropped");
                return false;
            }

            bool groundMeeting = IsGroundMeeting(result.Candidate);
            bool cancelled = !groundMeeting && IsCancelled(result);
            StationOrbitClass cls = result.LiveRead ? result.Match.Class : StationOrbitClass.Match;
            long miss100 = result.LiveRead ? RoundMissTo100m(result.Match.MissDistanceMeters) : -1;
            bool movedBySpeed = result.LiveRead && result.Match.MovedBySpeed;
            bool docked = IsDockedMeeting(result.Candidate);

            if (!byMission.TryGetValue(mission.Id, out Entry e))
            {
                e = new Entry
                {
                    Cancelled = cancelled,
                    Class = cls,
                    Miss100 = miss100,
                    MovedBySpeed = movedBySpeed,
                };
                byMission[mission.Id] = e;
                string seededName = null;
                if (cancelled)
                {
                    seededName = ResolveStationName(result, committed);
                    e.StandingReason = FormatStandingReason(seededName, cls, miss100, movedBySpeed, docked);
                }
                ParsekLog.Info(Tag,
                    $"Station loop seeded: mission='{mission.Name}' station={result.Candidate.StationPid.ToString(CultureInfo.InvariantCulture)}" +
                    $" cancelled={(cancelled ? "true" : "false")}" +
                    (groundMeeting ? " groundMeeting=true (met on the surface: the cancel does not apply)" : "") +
                    $" {FormatReading(result)}" +
                    (cancelled ? " -> no loop unit (first reading since the load; no message)" : ""));
                return cancelled;
            }

            bool stateChanged = e.Cancelled != cancelled;
            bool readingChanged = cancelled
                && (e.Class != cls || e.Miss100 != miss100 || e.MovedBySpeed != movedBySpeed);
            if (!stateChanged && !readingChanged)
                return cancelled;

            e.Cancelled = cancelled;
            e.Class = cls;
            e.Miss100 = miss100;
            e.MovedBySpeed = movedBySpeed;
            string stationName = ResolveStationName(result, committed);
            e.StandingReason = cancelled
                ? FormatStandingReason(stationName, cls, miss100, movedBySpeed, docked)
                : null;
            string stateWord = cancelled ? (stateChanged ? "cancelled" : "reading-" + cls.ToString()) : "resumed";
            // Rate-limited: the Missions window rebuilds every frame from a live read, so a loaded
            // station within physics noise of the limit would otherwise log every frame. The key
            // carries the mission and the new state, so a real change still prints at once.
            ParsekLog.InfoRateLimited(Tag, "station-loop|" + mission.Id + "|" + stateWord,
                (cancelled
                    ? (stateChanged ? "Station loop cancelled" : "Station loop still cancelled, reading changed")
                    : "Station loop resumed") +
                $": mission='{mission.Name}' station={result.Candidate.StationPid.ToString(CultureInfo.InvariantCulture)}" +
                $" name='{stationName ?? "?"}' {FormatReading(result)}" +
                (cancelled ? " -> no loop unit until the station matches again" : " -> the loop unit is built again"),
                MinMessageSpacingSeconds);

            if (!stateChanged)
                return cancelled;

            // A message posts at the transition or never (MinMessageSpacingSeconds).
            double clock = ParsekLog.LogClockSeconds();
            if (clock - e.LastMessageClock >= MinMessageSpacingSeconds)
            {
                string message = cancelled
                    ? FormatStoppedMessage(stationName, mission.Name, cls, movedBySpeed, docked)
                    : FormatResumedMessage(stationName, mission.Name, docked);
                ParsekLog.ScreenMessage(message, MessageDurationSeconds);
                ParsekLog.Info(Tag, $"Station loop screen message: mission='{mission.Name}' text='{message}'");
                e.LastMessageClock = clock;
            }
            else
            {
                ParsekLog.InfoRateLimited(Tag, "station-loop-suppressed|" + mission.Id + "|" + stateWord,
                    $"Station loop screen message suppressed: mission='{mission.Name}' cancelled={(cancelled ? "true" : "false")}" +
                    $" (last message {(clock - e.LastMessageClock).ToString("F1", CultureInfo.InvariantCulture)}s ago," +
                    $" spacing {MinMessageSpacingSeconds.ToString("F0", CultureInfo.InvariantCulture)}s; not posted later)",
                    MinMessageSpacingSeconds);
            }
            return cancelled;
        }

        /// <summary>
        /// Notes one build's station reading for a route's backing mission (step 7): the same
        /// verdict as the cancel (a meeting on the ground is never not-matched), stored for
        /// <see cref="TryGetRouteBackingReading"/>, no unit cancelled and no screen message. A
        /// mission that meets no station forgets its reading. The first reading after a load and
        /// each change of the verdict, of the class or of the rounded miss while not matched log
        /// one Info line (the change rate-limited per mission and new state); an unchanged reading
        /// allocates nothing.
        /// </summary>
        private static void ObserveRouteBacking(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            ObserveRouteReading(byRouteBacking, "Station route reading", "station-route|",
                mission, result, committed);
        }

        /// <summary>
        /// Notes one build's ORIGIN station reading for a route's backing mission
        /// (<see cref="StationOriginLock.Read"/>): the same verdict and the same rules as the
        /// destination reading (<see cref="ObserveRouteBacking"/>), kept for
        /// <see cref="TryGetRouteBackingOriginReading"/>; no unit is cancelled and no screen
        /// message is posted here. A build that read nothing (NotEvaluated) or a mission that is
        /// not a route's backing mission changes nothing; a result with no candidate forgets the
        /// reading.
        /// </summary>
        internal static void ObserveRouteBackingOrigin(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated
                || !IsRouteBackingMissionId(mission.Id))
                return;
            ObserveRouteReading(byRouteBackingOrigin, "Station route origin reading", "station-route-origin|",
                mission, result, committed);
        }

        /// <summary>
        /// Drops the ORIGIN station reading of a route backing mission whose route no longer
        /// starts at an orbital station (its trip has no <see cref="MissionTrip.StartFocus"/> at
        /// a build, e.g. the route was re-trimmed to another start), so a stale reading does not
        /// outlive the origin until the next load. A mission that is not a route's backing
        /// mission, or has no origin reading, changes nothing and logs nothing.
        /// </summary>
        internal static void ForgetRouteBackingOrigin(Mission mission)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id) || !IsRouteBackingMissionId(mission.Id))
                return;
            if (byRouteBackingOrigin.Remove(mission.Id))
                ParsekLog.Verbose(Tag,
                    $"Station route origin reading: mission='{mission.Name}' no longer starts at an orbital station; reading dropped");
        }

        /// <summary>Notes one build's NEXT station reading for a route's backing mission
        /// (<see cref="StationNextLock.Read"/>), by the rules of
        /// <see cref="ObserveRouteBackingOrigin"/>, for
        /// <see cref="TryGetRouteBackingNextReading"/>.</summary>
        internal static void ObserveRouteBackingNext(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated
                || !IsRouteBackingMissionId(mission.Id))
                return;
            ObserveRouteReading(byRouteBackingNext, "Station route next reading", "station-route-next|",
                mission, result, committed);
        }

        /// <summary>Drops the NEXT station reading of a route backing mission that no longer flies
        /// on to one. Changes and logs nothing for any other mission.</summary>
        internal static void ForgetRouteBackingNext(Mission mission)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id) || !IsRouteBackingMissionId(mission.Id))
                return;
            if (byRouteBackingNext.Remove(mission.Id))
                ParsekLog.Verbose(Tag,
                    $"Station route next reading: mission='{mission.Name}' flies on to no station any more; reading dropped");
        }

        private static void ObserveRouteReading(
            Dictionary<string, StationLoopReading> map, string label, string rateKeyPrefix,
            Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (!result.HaveCandidate)
            {
                if (map.Remove(mission.Id))
                    ParsekLog.Verbose(Tag,
                        $"{label}: mission='{mission.Name}' meets no station any more; reading dropped");
                return;
            }
            bool groundMeeting = IsGroundMeeting(result.Candidate);
            bool notMatched = !groundMeeting && IsCancelled(result);
            StationOrbitClass cls = notMatched ? result.Match.Class : StationOrbitClass.Match;
            long miss100 = notMatched ? RoundMissTo100m(result.Match.MissDistanceMeters) : -1;
            bool movedBySpeed = notMatched && result.Match.MovedBySpeed;
            uint pid = result.Candidate.StationPid;
            string guid = result.Candidate.StationGuid;

            bool seeded = !map.TryGetValue(mission.Id, out StationLoopReading prev);
            if (!seeded
                && prev.NotMatched == notMatched && prev.Class == cls && prev.Miss100 == miss100
                && prev.MovedBySpeed == movedBySpeed && prev.StationPid == pid && string.Equals(prev.StationGuid, guid, StringComparison.Ordinal))
                return;

            var reading = new StationLoopReading
            {
                NotMatched = notMatched,
                Class = cls,
                Miss100 = miss100,
                MovedBySpeed = movedBySpeed,
                StationPid = pid,
                StationGuid = guid,
                StationName = ResolveStationName(result, committed),
            };
            map[mission.Id] = reading;
            string text = $": mission='{mission.Name}' station={pid.ToString(CultureInfo.InvariantCulture)}" +
                $" name='{reading.StationName ?? "?"}' notMatched={(notMatched ? "true" : "false")}" +
                (groundMeeting ? " groundMeeting=true" : "") +
                $" {FormatReading(result)}" +
                (notMatched
                    ? " -> the route holds its runs and hides its ghost until the station matches again"
                    : " -> the route runs");
            if (seeded)
            {
                ParsekLog.Info(Tag, label + " seeded" + text);
                return;
            }
            string stateWord = notMatched ? (prev.NotMatched ? "reading-" + cls.ToString() : "not-matched") : "matched";
            ParsekLog.InfoRateLimited(Tag, rateKeyPrefix + mission.Id + "|" + stateWord,
                label + " changed" + text, MinMessageSpacingSeconds);
        }

        /// <summary>
        /// Notes one route tick's station hold for a loop route (<paramref name="held"/>: the
        /// route's origin station, or a station its backing flight docks with that is one of the
        /// route's stops, does not match its last reading <paramref name="reading"/>; the
        /// Logistics side decides that, origin first). The resumed message names the station the
        /// route was held for. The first observation after a load (or after
        /// <see cref="ForgetRouteHold"/>) seeds the memory without a message; a change of
        /// <paramref name="held"/> afterwards posts one screen message
        /// (<see cref="FormatRoutePausedMessage"/> / <see cref="FormatRouteResumedMessage"/>) at
        /// the transition, at most one per <see cref="MinMessageSpacingSeconds"/> per route; a
        /// transition the spacing blocks is logged as suppressed and never posted later. A
        /// change of the reading while held is noted without a message. An unchanged state
        /// allocates nothing. A route that is never held never posts.
        /// </summary>
        internal static void ObserveRouteHold(
            string routeId, string routeName, bool held, in StationLoopReading reading, bool heldForOrigin = false)
        {
            if (string.IsNullOrEmpty(routeId))
                return;
            StationOrbitClass cls = held ? reading.Class : StationOrbitClass.Match;
            bool movedBySpeed = held && reading.MovedBySpeed;
            if (!byRoute.TryGetValue(routeId, out Entry e))
            {
                byRoute[routeId] = new Entry
                {
                    Cancelled = held, Class = cls, MovedBySpeed = movedBySpeed,
                    HeldStationName = held ? reading.StationName : null,
                    HeldForOrigin = held && heldForOrigin,
                };
                string seededLine =
                    $"Station route hold seeded: route='{routeName ?? "?"}' id={routeId} held={(held ? "true" : "false")}" +
                    (held ? $" class={cls} bySpeed={(movedBySpeed ? "true" : "false")} station='{reading.StationName ?? "?"}'" : "") +
                    " (first reading since the load or since the route last ran; no message)";
                // A route that is not held is the common case (every loop route seeds once per
                // load and after every pause): Verbose; a route seeded held is worth Info.
                if (held)
                    ParsekLog.Info(Tag, seededLine);
                else
                    ParsekLog.Verbose(Tag, seededLine);
                return;
            }

            bool stateChanged = e.Cancelled != held;
            if (!stateChanged)
            {
                if (held)
                    e.HeldForOrigin = heldForOrigin;
                if (held && (e.Class != cls || e.MovedBySpeed != movedBySpeed
                    || !string.Equals(e.HeldStationName, reading.StationName, StringComparison.Ordinal)))
                {
                    e.Class = cls;
                    e.MovedBySpeed = movedBySpeed;
                    e.HeldStationName = reading.StationName;
                    ParsekLog.InfoRateLimited(Tag, "station-route-hold|" + routeId + "|reading-" + cls,
                        $"Station route hold reading changed: route='{routeName ?? "?"}' id={routeId} class={cls}" +
                        $" bySpeed={(movedBySpeed ? "true" : "false")} station='{reading.StationName ?? "?"}' (still held; no message)",
                        MinMessageSpacingSeconds);
                }
                return;
            }

            string releasedStation = e.HeldStationName ?? reading.StationName;
            e.Cancelled = held;
            e.Class = cls;
            e.MovedBySpeed = movedBySpeed;
            e.HeldStationName = held ? reading.StationName : null;
            e.HeldForOrigin = held && heldForOrigin;
            string stateWord = held ? "held" : "released";
            double clock = ParsekLog.LogClockSeconds();
            if (clock - e.LastMessageClock >= MinMessageSpacingSeconds)
            {
                string message = held
                    ? FormatRoutePausedMessage(routeName, reading.StationName, cls, movedBySpeed)
                    : FormatRouteResumedMessage(routeName, releasedStation);
                ParsekLog.ScreenMessage(message, MessageDurationSeconds);
                ParsekLog.Info(Tag, $"Station route hold screen message: route='{routeName ?? "?"}' id={routeId}" +
                    $" {stateWord} text='{message}'");
                e.LastMessageClock = clock;
            }
            else
            {
                ParsekLog.InfoRateLimited(Tag, "station-route-hold-suppressed|" + routeId + "|" + stateWord,
                    $"Station route hold screen message suppressed: route='{routeName ?? "?"}' id={routeId} {stateWord}" +
                    $" (last message {(clock - e.LastMessageClock).ToString("F1", CultureInfo.InvariantCulture)}s ago," +
                    $" spacing {MinMessageSpacingSeconds.ToString("F0", CultureInfo.InvariantCulture)}s; not posted later)",
                    MinMessageSpacingSeconds);
            }
        }

        /// <summary>True when the route's station hold memory says it is held;
        /// <paramref name="heldForOrigin"/> is true when it is held for its origin station, false
        /// for a stop's. False (and false) when the route is not held or was not observed since
        /// the last load or <see cref="ForgetRouteHold"/>.</summary>
        internal static bool TryGetRouteHoldKind(string routeId, out bool heldForOrigin)
        {
            heldForOrigin = false;
            if (string.IsNullOrEmpty(routeId) || !byRoute.TryGetValue(routeId, out Entry e) || !e.Cancelled)
                return false;
            heldForOrigin = e.HeldForOrigin;
            return true;
        }

        /// <summary>Forgets a route's station hold memory (the route stopped running: paused,
        /// broken or gone), so its next observation seeds without a message.</summary>
        internal static void ForgetRouteHold(string routeId)
        {
            if (!string.IsNullOrEmpty(routeId) && byRoute.Remove(routeId))
                ParsekLog.Verbose(Tag, $"Station route hold memory dropped: id={routeId} (the route is not running)");
        }

        /// <summary>Forgets every reading and launch the loop build of a mission that is not kept (the
        /// Create Route window's trial route) left under its id, so none of them reaches the next one.</summary>
        internal static void ForgetTrialBuild(string backingMissionId)
        {
            if (backingMissionId == null)
                return;
            byRouteBacking.Remove(backingMissionId);
            byRouteBackingOrigin.Remove(backingMissionId);
            byRouteBackingNext.Remove(backingMissionId);
            StationLaunchCommitment.Forget(backingMissionId);
        }

        /// <summary>The last station reading of a route's backing mission
        /// (<paramref name="backingMissionId"/>, <c>&lt;routeId&gt;-backing</c>); false when that
        /// mission was not read since the last load or meets no station.</summary>
        internal static bool TryGetRouteBackingReading(string backingMissionId, out StationLoopReading reading)
        {
            reading = default(StationLoopReading);
            return !string.IsNullOrEmpty(backingMissionId)
                && byRouteBacking.TryGetValue(backingMissionId, out reading);
        }

        /// <summary>The last ORIGIN station reading of a route's backing mission
        /// (<see cref="ObserveRouteBackingOrigin"/>); false when that mission was not read since
        /// the last load or its route does not start at an orbital station.</summary>
        internal static bool TryGetRouteBackingOriginReading(string backingMissionId, out StationLoopReading reading)
        {
            reading = default(StationLoopReading);
            return !string.IsNullOrEmpty(backingMissionId)
                && byRouteBackingOrigin.TryGetValue(backingMissionId, out reading);
        }

        /// <summary>The last NEXT station reading of a route's backing mission
        /// (<see cref="ObserveRouteBackingNext"/>); false when that mission was not read since the
        /// last load or its route flies on to no other station.</summary>
        internal static bool TryGetRouteBackingNextReading(string backingMissionId, out StationLoopReading reading)
        {
            reading = default(StationLoopReading);
            return !string.IsNullOrEmpty(backingMissionId)
                && byRouteBackingNext.TryGetValue(backingMissionId, out reading);
        }

        /// <summary>The standing reason of a cancelled mission loop, or null when it is not
        /// cancelled (or was not read since the last load).</summary>
        internal static string StandingReason(string missionId)
        {
            if (string.IsNullOrEmpty(missionId) || !byMission.TryGetValue(missionId, out Entry e))
                return null;
            return e.Cancelled ? e.StandingReason : null;
        }

        /// <summary>Clears the transition memory: called by every scenario load, so the first
        /// reading after it seeds instead of posting a message. Bumps
        /// <see cref="ReadingsEpoch"/>, so a route's loop clock reads its station again at its
        /// next resolve.</summary>
        internal static void ResetForLoad()
        {
            int count = byMission.Count;
            int routes = byRouteBacking.Count + byRouteBackingOrigin.Count + byRouteBackingNext.Count;
            int holds = byRoute.Count;
            byMission.Clear();
            byRouteBacking.Clear();
            byRouteBackingOrigin.Clear();
            byRouteBackingNext.Clear();
            byRoute.Clear();
            unchecked { readingsEpoch++; }
            if (count > 0 || routes > 0 || holds > 0)
                ParsekLog.Verbose(Tag, $"Station loop transition memory cleared on load: missions={count.ToString(CultureInfo.InvariantCulture)}" +
                    $" routeReadings={routes.ToString(CultureInfo.InvariantCulture)}" +
                    $" routeHolds={holds.ToString(CultureInfo.InvariantCulture)}");
        }

        internal static void ResetForTesting()
        {
            byMission.Clear();
            byRouteBacking.Clear();
            byRouteBackingOrigin.Clear();
            byRouteBackingNext.Clear();
            byRoute.Clear();
            unchecked { readingsEpoch++; }
        }

        // The reading tokens of a station loop / route reading line: lock=<State> alone when no
        // live read ran, else the live fields and lock=<State> last (lock plan step 1b), so the
        // lock state is in every reading line the lanes read.
        internal static string FormatReading(in StationLockResult result)
        {
            var ic = CultureInfo.InvariantCulture;
            if (!result.LiveRead)
                return "lock=" + result.State.ToString();
            StationOrbitMatchResult m = result.Match;
            return "class=" + m.Class.ToString() +
                " miss=" + (double.IsNaN(m.MissDistanceMeters) ? "n/a" : m.MissDistanceMeters.ToString("F0", ic) + "m") +
                " limit=" + (double.IsNaN(m.MoveLimitMeters) ? "n/a" : m.MoveLimitMeters.ToString("F0", ic) + "m") +
                " reason='" + (m.Reason ?? "-") + "'" +
                " speedDelta=" + (double.IsNaN(m.SpeedDeltaMetersPerSecond) || double.IsInfinity(m.SpeedDeltaMetersPerSecond) ? "n/a"
                    : StationOrbitMatch.FormatSpeed(m.SpeedDeltaMetersPerSecond) + "m/s") +
                " speedLimit=" + StationOrbitMatch.FormatSpeed(StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond) + "m/s" +
                " speedFrom=" + (result.HaveMeeting ? result.Meeting.VelocitySource.ToString() : "n/a") +
                " lock=" + result.State.ToString();
        }

        private static string NameOr(string name, string fallback)
        {
            return string.IsNullOrEmpty(name) ? fallback : name;
        }
    }
}
