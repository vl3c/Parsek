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
    // again. A route's backing mission is left to the Logistics read side (step 7), and a meeting
    // recorded on the ground (a rover docking with a base) is not an orbiting station: its target
    // reads NotAnOrbit by construction, so the cancel does not apply to it.
    //
    // The player learns it inside the no-new-UI rule: one screen message when a loop stops and one
    // when it resumes (an event that changed something), and the standing reason in the Missions
    // tab's existing next-launch warning hover. The transition memory below is runtime only and
    // cleared on every scenario load, so the first evaluation after a load only seeds it: a load
    // never posts a message for a state the save already had.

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
            public double LastMessageClock = double.NegativeInfinity;
            public string StandingReason;
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>True for a mission the cancel applies to: not null and not a route's backing
        /// mission (the Logistics read side, step 7, owns those). Pure.</summary>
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
        /// is cancelled: what stopped it, in the player's words. Pure.
        /// </summary>
        internal static string FormatStandingReason(string stationName, StationOrbitClass cls, long miss100)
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
            if (!AppliesTo(mission) || string.IsNullOrEmpty(mission.Id)
                || result.State == StationLockState.NotEvaluated)
                return false;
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

            if (!byMission.TryGetValue(mission.Id, out Entry e))
            {
                e = new Entry
                {
                    Cancelled = cancelled,
                    Class = cls,
                    Miss100 = miss100,
                };
                byMission[mission.Id] = e;
                string seededName = null;
                if (cancelled)
                {
                    seededName = ResolveStationName(result, committed);
                    e.StandingReason = FormatStandingReason(seededName, cls, miss100);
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
            bool readingChanged = cancelled && (e.Class != cls || e.Miss100 != miss100);
            if (!stateChanged && !readingChanged)
                return cancelled;

            e.Cancelled = cancelled;
            e.Class = cls;
            e.Miss100 = miss100;
            string stationName = ResolveStationName(result, committed);
            e.StandingReason = cancelled ? FormatStandingReason(stationName, cls, miss100) : null;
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

        /// <summary>The standing reason of a cancelled mission loop, or null when it is not
        /// cancelled (or was not read since the last load).</summary>
        internal static string StandingReason(string missionId)
        {
            if (string.IsNullOrEmpty(missionId) || !byMission.TryGetValue(missionId, out Entry e))
                return null;
            return e.Cancelled ? e.StandingReason : null;
        }

        /// <summary>Clears the transition memory: called by every scenario load, so the first
        /// reading after it seeds instead of posting a message.</summary>
        internal static void ResetForLoad()
        {
            int count = byMission.Count;
            byMission.Clear();
            if (count > 0)
                ParsekLog.Verbose(Tag, $"Station loop transition memory cleared on load: missions={count.ToString(CultureInfo.InvariantCulture)}");
        }

        internal static void ResetForTesting()
        {
            byMission.Clear();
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
                " reason='" + (m.Reason ?? "-") + "'";
        }

        private static string NameOr(string name, string fallback)
        {
            return string.IsNullOrEmpty(name) ? fallback : name;
        }
    }
}
