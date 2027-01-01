using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station hold of a supply route (todo LOOPED-DOCK-LIVE-STATION step 7). A route sends its ghost to
    // the REAL station, whose resources the player uses, so it runs only while that station still passes the
    // recorded meeting point (StationOrbitMatch.Classify reads Match). The readings a route's backing mission
    // took at its last build are kept here for the Logistics read side, which holds the route's runs and
    // hides its ghost. The unit is built all the same, so the route's loop clock consumes its dock crossings
    // as held runs and no delivery without a ghost fires on resume. Nothing is stored in the save.
    // A looped mission never comes here: it replays ghosts, and is handed its stations as its flight knows
    // them (StationsAsFlown).
    // A meeting recorded on the ground (a rover docking with a base) is not an orbiting station: its target
    // reads NotAnOrbit by construction, so it holds nothing.
    //
    // The player learns it inside the no-new-UI rule: one screen message when a route is held and one when it
    // resumes, naming the cause (the station moved off the orbit, passes the meeting point at a different
    // speed, orbits another body, is not in a stable orbit, or is gone) and the fix (ObserveRouteHold, driven
    // by the Logistics route tick, which alone knows whether the station is one of the route's stops). The
    // transition memory is runtime only and cleared on every scenario load, so the first evaluation after a
    // load only seeds it: a load never posts a message for a state the save already had.

    /// <summary>
    /// The last station reading of a route's backing mission (looped station dock step 7): the
    /// verdict <see cref="StationLoopCancel.IsCancelled"/> gives (a meeting on the ground excluded), kept for
    /// the Logistics read side, which maps a non-match onto the route's existing EndpointLost hold and hides the route's ghost. Runtime only.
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
        /// <summary>How far off it is, for the player's text ("3.2 km off"),
        /// or null when that is not known or does not apply (gone, on another body).</summary>
        public string HowFarOff;
        /// <summary>The orbit the route expects it on and the one it is on now, for the player's text
        /// (<see cref="StationOrbitShape.Describe"/>), or null when not known or not in orbit.</summary>
        public string ExpectedOrbit, OrbitNow;
    }

    internal static class StationLoopCancel
    {
        internal const string Tag = StationPhaseLock.Tag;

        /// <summary>The id suffix of a route's synthesized backing mission
        /// (<c>RouteBackingMission.BuildMission</c>: "&lt;routeId&gt;-backing"). A player mission's id
        /// is a 32-digit hex guid and never carries it. Pinned by StationLoopCancelTests.</summary>
        internal const string RouteBackingIdSuffix = "-backing";

        /// <summary>Real seconds between two screen messages for one route: a station whose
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

        private sealed class Entry
        {
            public bool Cancelled;
            public StationOrbitClass Class;
            public bool MovedBySpeed;
            public double LastMessageClock = double.NegativeInfinity;
            // The name of the station the route is held for, so the resumed
            // message names the station that held it (a route can be held for its origin
            // station or a stop's).
            public string HeldStationName;
            public uint HeldStationPid;
            // True when the route is held for its origin station, false for a
            // stop's. The hold ends silently (no resumed message) when the reading of THIS kind
            // is gone (RouteStationOrbitGate.ObserveHold).
            public bool HeldForOrigin;
        }

        // A supply route's station hold memory (ObserveRouteHold), keyed by route id: Cancelled =
        // held for its origin or stop station. Seeded without a message, one message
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
        // from its destination to one more station, and the stops after that), keyed by NextKey. Same
        // rules as byRouteBacking.
        private static readonly Dictionary<string, StationLoopReading> byRouteBackingNext =
            new Dictionary<string, StationLoopReading>(StringComparer.Ordinal);

        // The route backing missions' FIRST station readings: the station a route that starts on the ground goes up to before
        // it leaves for another planet, keyed by backing mission id. Same rules as byRouteBacking.
        private static readonly Dictionary<string, StationLoopReading> byRouteBackingFirst =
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

        /// <summary>True for the synthesized mission of a supply route. Pure.</summary>
        internal static bool IsRouteBackingMissionId(string missionId)
        {
            return missionId != null
                && ShipRowId.Recorded(missionId).EndsWith(RouteBackingIdSuffix, StringComparison.Ordinal);
        }

        /// <summary>
        /// True when the lock found the one station outside the mission, read its meeting point
        /// and the live station does not match it (<see cref="StationLockState.NotMatched"/>):
        /// a route waits for it. Every other state (Locked, no station, two stations, no meeting
        /// point, no constraint, not evaluated) holds nothing. Pure.
        /// </summary>
        internal static bool IsCancelled(in StationLockResult result)
        {
            return result.State == StationLockState.NotMatched
                && result.LiveRead
                && result.Match.Class != StationOrbitClass.Match;
        }

        /// <summary>
        /// True when the recorded meeting happened on the ground: the carrier's track section at
        /// the meeting instant is landed or splashed (a rover docking with a base), or the stack it
        /// docked into stands there (a ship that came straight down onto the port was never landed
        /// itself). Such a target is not an orbiting station: it reads NotAnOrbit live by construction, so
        /// no route waits for its orbit. Pure.
        /// </summary>
        internal static bool IsGroundMeeting(in StationMeetingCandidate candidate)
        {
            if (candidate.Origin == StationMeetingOrigin.RelativeSection)
                return IsSurfaceEnvironment(candidate.Section.environment);
            if (candidate.DockedStack != null && MissionPeriodicity.StandsAt(candidate.DockedStack, candidate.DockedStack.StartUT))
                return true;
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

        /// <summary>
        /// The screen message when a supply route is held for its station (the transition into
        /// the hold): the route, the cause, how far off the station is
        /// (<see cref="StationLoopReading.HowFarOff"/>, when known; owner, 2026-12-29), the orbit the
        /// route expects it on (owner, 2027-01-01) and the
        /// fix, e.g. "Supply route Fuel Run paused: Station Alpha was moved off the orbit the
        /// route was recorded to (3.2 km off; expected orbit Ap ...). Put it back to resume deliveries." Pure.
        /// </summary>
        internal static string FormatRoutePausedMessage(
            string routeName, string stationName, StationOrbitClass cls, bool movedBySpeed, string howFarOff = null,
            string expectedOrbit = null)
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
                case StationOrbitClass.LeftItsPlace:
                    cause = station + " was moved away from its place on this route";
                    fix = "put it back within 100 m of it to resume deliveries";
                    break;
                case StationOrbitClass.Moved when movedBySpeed:
                    cause = station + " now passes the docking point at a different speed";
                    break;
                default:
                    cause = station + " was moved off the orbit the route was recorded to";
                    fix = "put it back to resume deliveries";
                    break;
            }
            if (!string.IsNullOrEmpty(expectedOrbit))
                howFarOff = (string.IsNullOrEmpty(howFarOff) ? "" : howFarOff + "; ") + "expected orbit " + expectedOrbit;
            if (!string.IsNullOrEmpty(howFarOff))
                cause += " (" + howFarOff + ")";
            return RouteHead(routeName) + " paused: " + cause + ". " + AsSentence(fix);
        }

        /// <summary>
        /// How far off its recorded orbit a moved station is (owner, 2026-12-29): the distance its
        /// orbit passes the recorded place at, or, when that is inside the limit, its speed
        /// against the recorded one there. Against the
        /// orbit the recordings leave the station on when there is one, the same as the expected orbit.
        /// Then, how far the ship can follow it (<see cref="StationOrbitMatchResult.FarthestMeters"/>).
        /// Null for every other class. Pure.
        /// </summary>
        internal static string FormatHowFarOff(in StationOrbitMatchResult match)
        {
            if (match.Class != StationOrbitClass.Moved)
                return null;
            bool asLeft = StationOrbitMatch.IsFinite(match.LeftMissMeters);
            double miss = asLeft ? match.LeftMissMeters : match.MissDistanceMeters;
            double speed = asLeft ? match.LeftSpeedDeltaMetersPerSecond : match.SpeedDeltaMetersPerSecond;
            string off = miss <= match.MoveLimitMeters && StationOrbitMatch.IsFinite(speed)
                ? speed.ToString("F1", CultureInfo.InvariantCulture) + " m/s off"
                : FormatDistance(miss, " off");
            // Rounded down, so that a station out of reach never reads as one within it.
            if (off != null && match.FarthestMeters > 0.0 && match.FarthestMeters < miss)
                off += ", the ship can follow it up to " + FormatDistance(
                    match.FarthestMeters < 1000.0 ? Math.Floor(match.FarthestMeters) : Math.Floor(match.FarthestMeters / 100.0) * 100.0, "");
            return off;
        }

        /// <summary>How far a base on the ground is from its recorded place, or null when that is
        /// not known (it is in space or on another body). Pure.</summary>
        internal static string FormatHowFarAway(double meters)
        {
            return FormatDistance(meters, " away");
        }

        private static string FormatDistance(double meters, string suffix)
        {
            if (!StationOrbitMatch.IsFinite(meters) || meters < 0.0)
                return null;
            return (meters < 1000.0
                ? meters.ToString("F0", CultureInfo.InvariantCulture) + " m"
                : FormatKm(meters) + " km") + suffix;
        }

        internal static string FormatKm(double meters)
        {
            return (meters / 1000.0).ToString(Math.Abs(meters) < 1e6 ? "F1" : "F0", CultureInfo.InvariantCulture);
        }

        /// <summary>The screen message when a supply route's station hold ends. Pure.</summary>
        internal static string FormatRouteResumedMessage(
            string routeName, string stationName, StationOrbitClass heldFor = StationOrbitClass.Moved)
        {
            return RouteHead(routeName) + " resumed: " + NameOr(stationName, StationFallbackName)
                + (heldFor == StationOrbitClass.LeftItsPlace ? " is back in its place." : " is back on its recorded orbit.");
        }

        // The fix half as its own sentence.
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
        /// Notes one build's station reading for a route's backing mission (step 7): the
        /// verdict every reading takes (a meeting on the ground is never not-matched), stored for
        /// <see cref="TryGetRouteBackingReading"/>, no screen message. Changes nothing for a mission that is
        /// not a route's and for a build that read nothing (NotEvaluated). A mission that meets no
        /// station forgets its reading. The first reading after a load and
        /// each change of the verdict, of the class or of the rounded miss while not matched log
        /// one Info line (the change rate-limited per mission and new state); an unchanged reading
        /// allocates nothing.
        /// </summary>
        internal static void ObserveRouteBacking(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated
                || !IsRouteBackingMissionId(mission.Id))
                return;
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

        // The key of the next station's reading, and of the stops after it (`further` from 1 on, without a gap).
        private static string NextKey(string missionId, int further)
            => further > 0 ? missionId + "|" + further.ToString(CultureInfo.InvariantCulture) : missionId;

        /// <summary>Notes one build's NEXT station reading for a route's backing mission
        /// (<see cref="StationNextLock.Read"/>), by the rules of
        /// <see cref="ObserveRouteBackingOrigin"/>, for
        /// <see cref="TryGetRouteBackingNextReading"/>; <paramref name="further"/> counts the stops after
        /// it.</summary>
        internal static void ObserveRouteBackingNext(
            Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed, int further = 0)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated
                || !IsRouteBackingMissionId(mission.Id))
                return;
            ObserveRouteReading(byRouteBackingNext, "Station route next reading", "station-route-next|",
                mission, result, committed, NextKey(mission.Id, further));
        }

        /// <summary>Drops the NEXT station reading of a route backing mission that no longer flies
        /// on to one, and those of the stops after it, from <paramref name="from"/> on. Changes and logs
        /// nothing for any other mission.</summary>
        internal static void ForgetRouteBackingNext(Mission mission, int from = 0)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id) || !IsRouteBackingMissionId(mission.Id))
                return;
            if (RemoveNextReadings(mission.Id, from))
                ParsekLog.Verbose(Tag,
                    $"Station route next reading: mission='{mission.Name}' flies on to no " +
                    (from > 0 ? "further " : "") + "station any more; reading dropped");
        }

        private static bool RemoveNextReadings(string missionId, int from)
        {
            int n = from;
            while (byRouteBackingNext.Remove(NextKey(missionId, n)))
                n++;
            return n > from;
        }

        /// <summary>Notes one build's reading of the station a route's backing mission goes up to first on its way to
        /// another planet, by the rules of <see cref="ObserveRouteBackingOrigin"/>, for
        /// <see cref="TryGetRouteBackingFirstReading"/>.</summary>
        internal static void ObserveRouteBackingFirst(Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated
                || !IsRouteBackingMissionId(mission.Id))
                return;
            ObserveRouteReading(byRouteBackingFirst, "Station route first reading", "station-route-first|",
                mission, result, committed);
        }

        /// <summary>Drops the FIRST station reading of a route backing mission that no longer goes up to one from the
        /// ground. Changes and logs nothing for any other mission.</summary>
        internal static void ForgetRouteBackingFirst(Mission mission)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id) || !IsRouteBackingMissionId(mission.Id))
                return;
            if (byRouteBackingFirst.Remove(mission.Id))
                ParsekLog.Verbose(Tag,
                    $"Station route first reading: mission='{mission.Name}' goes up to no station first any more; reading dropped");
        }

        private static void ObserveRouteReading(
            Dictionary<string, StationLoopReading> map, string label, string rateKeyPrefix,
            Mission mission, in StationLockResult result, IReadOnlyList<Recording> committed, string key = null)
        {
            key = key ?? mission.Id;
            if (!result.HaveCandidate)
            {
                if (map.Remove(key))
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
            string howFarOff = notMatched ? FormatHowFarOff(result.Match) : null;
            DescribeOrbits(result.Match, out string expected, out string orbitNow);

            bool seeded = !map.TryGetValue(key, out StationLoopReading prev);
            if (!seeded
                && prev.NotMatched == notMatched && prev.Class == cls && prev.Miss100 == miss100
                && prev.MovedBySpeed == movedBySpeed && prev.StationPid == pid && string.Equals(prev.StationGuid, guid, StringComparison.Ordinal))
            {
                // The player's text alone follows a smaller change; no line, no rule reads it.
                if (!string.Equals(prev.HowFarOff, howFarOff, StringComparison.Ordinal)
                    || !string.Equals(prev.ExpectedOrbit, expected, StringComparison.Ordinal)
                    || !string.Equals(prev.OrbitNow, orbitNow, StringComparison.Ordinal))
                {
                    prev.HowFarOff = howFarOff;
                    prev.ExpectedOrbit = expected;
                    prev.OrbitNow = orbitNow;
                    map[key] = prev;
                }
                return;
            }

            var reading = new StationLoopReading
            {
                NotMatched = notMatched,
                Class = cls,
                Miss100 = miss100,
                MovedBySpeed = movedBySpeed,
                StationPid = pid,
                StationGuid = guid,
                StationName = ResolveStationName(result, committed),
                HowFarOff = howFarOff,
                ExpectedOrbit = expected,
                OrbitNow = orbitNow,
            };
            map[key] = reading;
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
            ParsekLog.InfoRateLimited(Tag, rateKeyPrefix + key + "|" + stateWord,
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
                    HeldStationPid = held ? reading.StationPid : 0u,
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
                {
                    e.HeldForOrigin = heldForOrigin;
                    e.HeldStationPid = reading.StationPid;
                }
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
            StationOrbitClass heldFor = e.Class;
            e.Cancelled = held;
            e.Class = cls;
            e.MovedBySpeed = movedBySpeed;
            e.HeldStationName = held ? reading.StationName : null;
            e.HeldStationPid = held ? reading.StationPid : 0u;
            e.HeldForOrigin = held && heldForOrigin;
            string stateWord = held ? "held" : "released";
            double clock = ParsekLog.LogClockSeconds();
            if (clock - e.LastMessageClock >= MinMessageSpacingSeconds)
            {
                string message = held
                    ? FormatRoutePausedMessage(routeName, reading.StationName, cls, movedBySpeed, reading.HowFarOff, reading.ExpectedOrbit)
                    : FormatRouteResumedMessage(routeName, releasedStation, heldFor);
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
        /// for a stop's, with the cause and the pid of that station or base. False (and defaults) when
        /// the route is not held or was not observed since the last load or <see cref="ForgetRouteHold"/>.</summary>
        internal static bool TryGetRouteHoldKind(
            string routeId, out bool heldForOrigin, out StationOrbitClass cls, out uint stationPid)
        {
            heldForOrigin = false;
            cls = StationOrbitClass.Match;
            stationPid = 0u;
            if (string.IsNullOrEmpty(routeId) || !byRoute.TryGetValue(routeId, out Entry e) || !e.Cancelled)
                return false;
            heldForOrigin = e.HeldForOrigin;
            cls = e.Class;
            stationPid = e.HeldStationPid;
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
            RemoveNextReadings(backingMissionId, 0);
            byRouteBackingFirst.Remove(backingMissionId);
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
        /// last load or its route flies on to no other station. <paramref name="further"/> counts the stops
        /// after it: the first one without a reading is the last asked for.</summary>
        internal static bool TryGetRouteBackingNextReading(
            string backingMissionId, out StationLoopReading reading, int further = 0)
        {
            reading = default(StationLoopReading);
            return !string.IsNullOrEmpty(backingMissionId)
                && byRouteBackingNext.TryGetValue(NextKey(backingMissionId, further), out reading);
        }

        /// <summary>The last FIRST station reading of a route's backing mission
        /// (<see cref="ObserveRouteBackingFirst"/>); false when that mission was not read since the
        /// last load or its route goes up to no station on its way to another planet.</summary>
        internal static bool TryGetRouteBackingFirstReading(string backingMissionId, out StationLoopReading reading)
        {
            reading = default(StationLoopReading);
            return !string.IsNullOrEmpty(backingMissionId)
                && byRouteBackingFirst.TryGetValue(backingMissionId, out reading);
        }

        /// <summary>Whether a station of the route's backing mission is out of the ship's reach by its last build, so the route
        /// sends none and draws none (<c>RouteStationOrbitGate</c>).</summary>
        internal static bool RouteBackingMissesAStation(string backingMissionId)
        {
            if (TryGetRouteBackingReading(backingMissionId, out StationLoopReading reading) && reading.NotMatched
                || TryGetRouteBackingOriginReading(backingMissionId, out reading) && reading.NotMatched
                || TryGetRouteBackingFirstReading(backingMissionId, out reading) && reading.NotMatched)
                return true;
            for (int n = 0; TryGetRouteBackingNextReading(backingMissionId, out reading, n); n++)
                if (reading.NotMatched)
                    return true;
            return false;
        }

        /// <summary>Clears the transition memory: called by every scenario load, so the first
        /// reading after it seeds instead of posting a message. Bumps
        /// <see cref="ReadingsEpoch"/>, so a route's loop clock reads its station again at its
        /// next resolve.</summary>
        internal static void ResetForLoad()
        {
            int routes = byRouteBacking.Count + byRouteBackingOrigin.Count + byRouteBackingNext.Count + byRouteBackingFirst.Count;
            int holds = byRoute.Count;
            byRouteBacking.Clear();
            byRouteBackingOrigin.Clear();
            byRouteBackingNext.Clear();
            byRouteBackingFirst.Clear();
            byRoute.Clear();
            unchecked { readingsEpoch++; }
            if (routes > 0 || holds > 0)
                ParsekLog.Verbose(Tag, $"Station route readings cleared on load:" +
                    $" routeReadings={routes.ToString(CultureInfo.InvariantCulture)}" +
                    $" routeHolds={holds.ToString(CultureInfo.InvariantCulture)}");
        }

        internal static void ResetForTesting()
        {
            byRouteBacking.Clear();
            byRouteBackingOrigin.Clear();
            byRouteBackingNext.Clear();
            byRouteBackingFirst.Clear();
            byRoute.Clear();
            unchecked { readingsEpoch++; }
        }

        // The reading tokens of a station loop / route reading line: lock=<State> alone when no
        // live read ran, else the live fields and lock=<State> last (lock plan step 1b), so the
        // lock state is in every reading line the lanes read.
        internal static string FormatReading(in StationLockResult result)
        {
            return (result.LiveRead ? FormatMatch(result.Match, result.HaveMeeting, result.Meeting) + " " : "")
                + "lock=" + result.State.ToString();
        }

        /// <summary>How a real station stands to a recorded meeting, for the log. Pure.</summary>
        internal static string FormatMatch(in StationOrbitMatchResult m, bool haveMeeting, in StationMeetingPoint meeting)
        {
            var ic = CultureInfo.InvariantCulture;
            DescribeOrbits(m, out string expected, out string orbitNow);
            return "class=" + m.Class.ToString() +
                " miss=" + (double.IsNaN(m.MissDistanceMeters) ? "n/a" : m.MissDistanceMeters.ToString("F0", ic) + "m") +
                " limit=" + (double.IsNaN(m.MoveLimitMeters) ? "n/a" : m.MoveLimitMeters.ToString("F0", ic) + "m") +
                " reason='" + (m.Reason ?? "-") + "'" +
                " speedDelta=" + (double.IsNaN(m.SpeedDeltaMetersPerSecond) || double.IsInfinity(m.SpeedDeltaMetersPerSecond) ? "n/a"
                    : StationOrbitMatch.FormatSpeed(m.SpeedDeltaMetersPerSecond) + "m/s") +
                " speedLimit=" + StationOrbitMatch.FormatSpeed(m.SpeedLimitMetersPerSecond) + "m/s" +
                " speedFrom=" + (haveMeeting ? meeting.VelocitySource.ToString() : "n/a") + FormatAsLeft(m, meeting)
                + (expected == null ? "" : " expectedOrbit='" + expected + "'")
                + (orbitNow == null ? "" : " orbitNow='" + orbitNow + "'");
        }

        // Both null for a station that matches or is gone (StationOrbitMatch.Classify fills neither).
        private static void DescribeOrbits(in StationOrbitMatchResult m, out string expected, out string now)
        {
            bool otherBody = m.Class == StationOrbitClass.OtherBody;
            expected = StationOrbitShape.Describe(m.ExpectedOrbit, m.ExpectedOrbit, otherBody);
            now = StationOrbitShape.Describe(m.OrbitNow, m.ExpectedOrbit, otherBody);
        }

        /// <summary>How it stands to the orbit on which the recordings leave it, where that was asked
        /// (<see cref="StationMeetingPoint.HasLeft"/>), and what the ship changes to follow it where it is farther off than a
        /// push brings it; empty otherwise. Pure.</summary>
        internal static string FormatAsLeft(in StationOrbitMatchResult m, in StationMeetingPoint meeting)
        {
            return (!m.IsFollowed ? "" : " follows=" + StationOrbitMatch.FormatSpeed(m.FollowsForMetersPerSecond) + "m/s")
                + (!meeting.HasLeft || double.IsNaN(m.LeftMissMeters) ? ""
                : " asLeft=" + (m.AsLeft ? "true" : "false") +
                  " leftUT=" + meeting.LeftUT.ToString("F1", CultureInfo.InvariantCulture) +
                  " leftFrom=" + (meeting.LeftAlone ? "station" : "docked-pair") +
                  " leftMiss=" + m.LeftMissMeters.ToString("F0", CultureInfo.InvariantCulture) + "m" +
                  " leftSpeedDelta=" + StationOrbitMatch.FormatSpeed(m.LeftSpeedDeltaMetersPerSecond) + "m/s");
        }

        private static string NameOr(string name, string fallback)
        {
            return string.IsNullOrEmpty(name) ? fallback : name;
        }
    }
}
