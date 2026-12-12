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
    // tab's existing next-launch warning hover. The transition memory below is runtime only and
    // cleared on every scenario load, so the first evaluation after a load only seeds it: a load
    // never posts a message for a state the save already had.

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
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        // The route backing missions' readings (step 7), keyed by backing mission id. Never
        // cancels a unit and never posts a message: the Logistics read side owns the route.
        private static readonly Dictionary<string, StationLoopReading> byRouteBacking =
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

        /// <summary>The screen message at the transition to cancelled.</summary>
        internal static string FormatStoppedMessage(string stationName, string missionName)
        {
            return "Loop stopped: " + NameOr(stationName, StationFallbackName)
                + " is no longer on the orbit " + NameOr(missionName, MissionFallbackName)
                + " was recorded to";
        }

        /// <summary>The screen message at the transition back to looping.</summary>
        internal static string FormatResumedMessage(string stationName, string missionName)
        {
            return "Loop resumed: " + NameOr(stationName, StationFallbackName)
                + " is back on the orbit " + NameOr(missionName, MissionFallbackName)
                + " was recorded to";
        }

        /// <summary>
        /// The standing reason the Missions tab's next-launch warning hover carries while the loop
        /// is cancelled: what stopped it, in the player's words. A station Moved by the speed check
        /// alone (<paramref name="movedBySpeed"/>: its path still passes the point) is named by its
        /// speed, not by a miss that is inside the limit. Pure.
        /// </summary>
        internal static string FormatStandingReason(
            string stationName, StationOrbitClass cls, long miss100, bool movedBySpeed = false)
        {
            string detail;
            switch (cls)
            {
                case StationOrbitClass.Gone:
                    detail = "it is gone";
                    break;
                case StationOrbitClass.NotAnOrbit:
                    detail = "it is not in a stable orbit";
                    break;
                case StationOrbitClass.OtherBody:
                    detail = "it orbits another body";
                    break;
                case StationOrbitClass.Moved when movedBySpeed:
                    detail = "it passes where the ships met at a different speed";
                    break;
                default:
                    detail = miss100 >= 0
                        ? "it passes " + (miss100 / 10.0).ToString("F1", CultureInfo.InvariantCulture)
                            + " km from where the ships met"
                        : "its orbit moved";
                    break;
            }
            return "Loop stopped: " + NameOr(stationName, StationFallbackName)
                + " is no longer on the recorded orbit (" + detail
                + "); it resumes when the station is back";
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
                    e.StandingReason = FormatStandingReason(seededName, cls, miss100, movedBySpeed);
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
            e.StandingReason = cancelled ? FormatStandingReason(stationName, cls, miss100, movedBySpeed) : null;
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
                    ? FormatStoppedMessage(stationName, mission.Name)
                    : FormatResumedMessage(stationName, mission.Name);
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
            if (!result.HaveCandidate)
            {
                if (byRouteBacking.Remove(mission.Id))
                    ParsekLog.Verbose(Tag,
                        $"Station route reading: mission='{mission.Name}' meets no station any more; reading dropped");
                return;
            }
            bool groundMeeting = IsGroundMeeting(result.Candidate);
            bool notMatched = !groundMeeting && IsCancelled(result);
            StationOrbitClass cls = notMatched ? result.Match.Class : StationOrbitClass.Match;
            long miss100 = notMatched ? RoundMissTo100m(result.Match.MissDistanceMeters) : -1;
            uint pid = result.Candidate.StationPid;
            string guid = result.Candidate.StationGuid;

            bool seeded = !byRouteBacking.TryGetValue(mission.Id, out StationLoopReading prev);
            if (!seeded
                && prev.NotMatched == notMatched && prev.Class == cls && prev.Miss100 == miss100
                && prev.StationPid == pid && string.Equals(prev.StationGuid, guid, StringComparison.Ordinal))
                return;

            var reading = new StationLoopReading
            {
                NotMatched = notMatched,
                Class = cls,
                Miss100 = miss100,
                StationPid = pid,
                StationGuid = guid,
                StationName = ResolveStationName(result, committed),
            };
            byRouteBacking[mission.Id] = reading;
            string text = $": mission='{mission.Name}' station={pid.ToString(CultureInfo.InvariantCulture)}" +
                $" name='{reading.StationName ?? "?"}' notMatched={(notMatched ? "true" : "false")}" +
                (groundMeeting ? " groundMeeting=true" : "") +
                $" {FormatReading(result)}" +
                (notMatched
                    ? " -> the route holds its runs and hides its ghost until the station matches again"
                    : " -> the route runs");
            if (seeded)
            {
                ParsekLog.Info(Tag, "Station route reading seeded" + text);
                return;
            }
            string stateWord = notMatched ? (prev.NotMatched ? "reading-" + cls.ToString() : "not-matched") : "matched";
            ParsekLog.InfoRateLimited(Tag, "station-route|" + mission.Id + "|" + stateWord,
                "Station route reading changed" + text, MinMessageSpacingSeconds);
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
            int routes = byRouteBacking.Count;
            byMission.Clear();
            byRouteBacking.Clear();
            unchecked { readingsEpoch++; }
            if (count > 0 || routes > 0)
                ParsekLog.Verbose(Tag, $"Station loop transition memory cleared on load: missions={count.ToString(CultureInfo.InvariantCulture)}" +
                    $" routeReadings={routes.ToString(CultureInfo.InvariantCulture)}");
        }

        internal static void ResetForTesting()
        {
            byMission.Clear();
            byRouteBacking.Clear();
            unchecked { readingsEpoch++; }
        }

        private static string FormatReading(in StationLockResult result)
        {
            var ic = CultureInfo.InvariantCulture;
            if (!result.LiveRead)
                return "lock=" + result.State.ToString();
            StationOrbitMatchResult m = result.Match;
            return "class=" + m.Class.ToString() +
                " miss=" + (double.IsNaN(m.MissDistanceMeters) ? "n/a" : m.MissDistanceMeters.ToString("F0", ic) + "m") +
                " limit=" + (double.IsNaN(m.MoveLimitMeters) ? "n/a" : m.MoveLimitMeters.ToString("F0", ic) + "m") +
                " reason='" + (m.Reason ?? "-") + "'" +
                " speedDelta=" + StationOrbitMatch.FormatSpeed(m.SpeedDeltaMetersPerSecond) + "m/s" +
                " speedLimit=" + StationOrbitMatch.FormatSpeed(StationOrbitMatch.StationMoveToleranceDeltaV) + "m/s";
        }

        private static string NameOr(string name, string fallback)
        {
            return string.IsNullOrEmpty(name) ? fallback : name;
        }
    }
}
