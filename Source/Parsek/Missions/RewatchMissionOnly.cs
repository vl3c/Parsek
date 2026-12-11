using System;

namespace Parsek
{
    /// <summary>What a map camera focus target is, for the rewatch's map focus rule.</summary>
    internal enum RewatchMapFocusKind
    {
        /// <summary>No target (stock's own null guard handles it).</summary>
        None,
        /// <summary>The camera drone (it sits at the watched ghost; stock's camera reset focuses it).</summary>
        Drone,
        /// <summary>The map ProtoVessel of a ghost of the rewatched mission.</summary>
        MissionGhost,
        /// <summary>The map ProtoVessel of a ghost of any other mission.</summary>
        OtherGhost,
        /// <summary>A real vessel (a ship of the rewound world, an asteroid, a spawned craft).</summary>
        RealVessel,
        /// <summary>The body the watched ghost (and the drone) is in.</summary>
        WatchedBody,
        /// <summary>Any other body.</summary>
        OtherBody,
    }

    /// <summary>What the map focus rule does with one focus change.</summary>
    internal enum RewatchMapFocusStep
    {
        Allow,
        Refuse,
    }

    /// <summary>Where the rewatch's Tab key puts the map camera.</summary>
    internal enum RewatchTabRecenterTarget
    {
        /// <summary>Tab does nothing (outside the visit's map, a locked camera, nothing to focus).</summary>
        None,
        /// <summary>The watched ghost's map vessel: its icon is where the ghost is.</summary>
        WatchedGhost,
        /// <summary>The camera drone: it stands at the watched ghost while the ghost's icon is hidden.</summary>
        Drone,
    }

    /// <summary>
    /// The pure mission-only rule of a Mission Rewatch flight (docs/dev/design-mission-rewatch.md
    /// 2 and 8 row 2; owner rulings 2026-12-01 10:23Z, 15:34Z, 15:53Z and 18:14Z): only the
    /// rewatched mission's vessels and EVA kerbals can be watched, `[` `]` step between them
    /// alone (debris skipped; W does nothing, owner ruling 2026-12-09 22:50Z), the camera never
    /// leaves them for another body or vessel, and only the pause menu's exits leave. No Unity
    /// or KSP calls; the live sites feed plain values.
    /// </summary>
    internal static class RewatchMissionOnly
    {
        /// <summary>
        /// A recording of the rewatched mission: its tree is the visit's
        /// (<paramref name="visitTreeId"/>, null outside the visit's flight). Outside the visit
        /// every recording passes, so the rule changes nothing for a normal watch.
        /// </summary>
        internal static bool IsMember(string visitTreeId, string recordingTreeId)
        {
            if (visitTreeId == null)
                return true;
            return !string.IsNullOrEmpty(recordingTreeId)
                && string.Equals(visitTreeId, recordingTreeId, StringComparison.Ordinal);
        }

        /// <summary>
        /// A `[` `]` step candidate in a rewatch: a vessel or EVA kerbal of the mission (never
        /// debris) whose ghost is live and drawn. No body or range term: the far watch follows
        /// a member anywhere, and the drone moves to it.
        /// </summary>
        internal static bool IsCycleCandidate(bool member, bool debris, bool hasActiveGhost, bool coverageRetired)
        {
            return member && !debris && hasActiveGhost && !coverageRetired;
        }

        /// <summary>
        /// As the four-term candidate, plus the original-pass term (owner item 5, 2026-12-10:
        /// "rewatch should only work for the original recording, not the loops"; design 14): the
        /// clock is before the end of the member's line's original pass
        /// (<paramref name="originalPassEndUT"/>, the Profile line's end). A looping member keeps
        /// a cycling ghost after that end, which is a loop repeat, never the mission flying. An
        /// unknown end (NaN, no Profile line holds the recording) adds no term. `[` `]` and the
        /// next-ship pick read it.
        /// </summary>
        internal static bool IsCycleCandidate(bool member, bool debris, bool hasActiveGhost, bool coverageRetired,
            double originalPassEndUT, double nowUT)
        {
            return IsCycleCandidate(member, debris, hasActiveGhost, coverageRetired)
                && IsBeforeOriginalPassEnd(originalPassEndUT, nowUT);
        }

        /// <summary>The clock is before the original pass's end; an unknown end or clock passes.</summary>
        internal static bool IsBeforeOriginalPassEnd(double originalPassEndUT, double nowUT)
        {
            if (double.IsNaN(originalPassEndUT) || double.IsInfinity(originalPassEndUT) || double.IsNaN(nowUT))
                return true;
            return nowUT < originalPassEndUT;
        }

        /// <summary>
        /// A player's watch exit in the visit (the Stop Watching entries, a W* toggle, a watch
        /// press on the watched ghost) is refused: only the pause menu leaves a rewatch (owner
        /// rulings 2026-12-01 15:34Z, 2026-12-09 22:50Z). The far watch's own exits carry other
        /// reasons and pass.
        /// </summary>
        internal static bool RefusesWatchExit(bool inVisitFlight, bool playerStop)
        {
            return inVisitFlight && playerStop;
        }

        /// <summary>
        /// The map camera's focus rule in the visit (owner ruling 2026-12-01 18:14Z: no Tab or
        /// double-click focus on another body or vessel). Allowed: the mission's ghosts, the body
        /// the watched ghost is in (zoomed out), the drone (it stands at the watched ghost), a
        /// change from a target that is gone (stock re-focuses after a vessel is destroyed, and
        /// the camera must never keep a dead target), and a no-op focus of the current target.
        /// Everything else is refused. Outside the visit everything is allowed.
        /// </summary>
        internal static RewatchMapFocusStep DecideMapFocus(bool inVisitFlight, RewatchMapFocusKind kind,
            bool sameAsCurrent, bool currentTargetGone)
        {
            if (!inVisitFlight || sameAsCurrent || currentTargetGone)
                return RewatchMapFocusStep.Allow;
            switch (kind)
            {
                case RewatchMapFocusKind.None:
                case RewatchMapFocusKind.Drone:
                case RewatchMapFocusKind.MissionGhost:
                case RewatchMapFocusKind.WatchedBody:
                    return RewatchMapFocusStep.Allow;
                default:
                    return RewatchMapFocusStep.Refuse;
            }
        }

        /// <summary>
        /// Tab in the visit's map view (owner request 2026-12-04, design 12 item 6): stock's Tab
        /// cycling is off, so Tab puts the map camera back on the watched vessel after a
        /// double-click or Focus View centred the camera on its body. The target is the watched
        /// ghost's map vessel while its icon shows (the same "ready" the watch's map focus restore
        /// reads), else the drone, which stands at the ghost. Stock's camera keys are honoured:
        /// nothing while the camera controls are locked. Shift-Tab does the same.
        /// </summary>
        internal static RewatchTabRecenterTarget DecideTabRecenter(bool inVisitFlight, bool mapViewEnabled,
            bool tabPressed, bool cameraControlsUnlocked, bool watching, bool ghostIconReady, bool droneHasMapObject)
        {
            if (!inVisitFlight || !mapViewEnabled || !tabPressed || !cameraControlsUnlocked || !watching)
                return RewatchTabRecenterTarget.None;
            if (ghostIconReady)
                return RewatchTabRecenterTarget.WatchedGhost;
            return droneHasMapObject ? RewatchTabRecenterTarget.Drone : RewatchTabRecenterTarget.None;
        }

        /// <summary>What the rewatched mission's own Watch button does when pressed (design 8 row 2).</summary>
        internal enum MissionWatchPress
        {
            Nothing,
            Enter,
            Exit,
        }

        /// <summary>
        /// The Missions window's Watch button press. Outside a rewatch: today's W* toggle (exit
        /// when one of the mission's ghosts is watched, else enter the target). For the
        /// rewatched mission it is a plain Watch (owner ruling 2026-12-01 15:34Z: no W*, never an
        /// exit): enter the target unless it is already the watched ghost.
        /// </summary>
        internal static MissionWatchPress DecideMissionWatchPress(bool rewatchedMission, bool isWatchingThisMission,
            int watchTarget, int watchedIndex)
        {
            if (rewatchedMission)
                return watchTarget >= 0 && watchTarget != watchedIndex ? MissionWatchPress.Enter : MissionWatchPress.Nothing;
            if (isWatchingThisMission)
                return MissionWatchPress.Exit;
            return watchTarget >= 0 ? MissionWatchPress.Enter : MissionWatchPress.Nothing;
        }

        /// <summary>
        /// The Alarm Clock app's Switch To and the alarm dialog's Jump in a rewatch flight: both
        /// switch the active vessel, which a rewatch never does (owner ruling 2026-12-01 10:23Z),
        /// so they are greyed (Switch To) or hidden (Jump, as stock hides it) for every alarm.
        /// </summary>
        internal static bool GreysAlarmSwitch(bool inVisitFlight, bool alarmHasVessel)
        {
            return inVisitFlight && alarmHasVessel;
        }
    }
}
