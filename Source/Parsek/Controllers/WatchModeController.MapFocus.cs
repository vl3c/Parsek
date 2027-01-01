using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What moved the map camera's focus since the watch last looked (design-far-watch.md 12.1).</summary>
    internal enum WatchMapFocusMove
    {
        /// <summary>The focus is where it was.</summary>
        None,
        /// <summary>First look since the map opened or the watch moved to another ghost.</summary>
        Baseline,
        /// <summary>The focus came onto the watched vessel: its ghost's icon, or the camera drone.</summary>
        OntoWatched,
        /// <summary>The game or Parsek moved it: the focused object is gone, the ship changed, an icon was hidden.</summary>
        Automatic,
        /// <summary>The camera drone's switch took the focus away from what the player had picked.</summary>
        TakenByDroneSwitch,
        /// <summary>The player picked something else.</summary>
        Player,
    }

    /// <summary>
    /// The player's own map focus during a watch (todo WATCH-MAP-FOCUS-PULLED-BACK): once the player
    /// focuses something other than the watched vessel, a pending map focus restore is dropped and a
    /// hand-over to the next segment does not take the map back. The focus is the watch's again when
    /// the player focuses the watched vessel, closes the map, or asks for another ghost (Watch, W, a
    /// rewatch's [ and ]).
    /// </summary>
    internal partial class WatchModeController
    {
        private bool playerHoldsMapFocus;
        private bool mapFocusSeen;
        private MapObject lastSeenMapFocus;
        private bool lastSeenMapFocusIsVessel;
        private uint lastSeenMapFocusActivePid;
        private int lastSeenAutomaticMapFocusMoves;

        /// <summary>
        /// How long, in real seconds, the watched ghost's map icon may be hidden before the map
        /// focus leaves it. The gaps seen at a burn's end last one frame (up to 0.12 s in a slow
        /// one); each moved the focus to the camera drone and back, with stock's focus message
        /// both times (todo WATCH-MAP-ZOOMS-OUT-AT-SOI).
        /// </summary>
        internal const float HiddenIconGapSeconds = 0.25f;

        /// <summary>The ghost whose icon is hidden now and since when; pid 0 while it shows.</summary>
        internal struct HiddenIconGap
        {
            internal uint GhostPid;
            internal float SinceRealtime;
        }

        private HiddenIconGap hiddenIconGap;

        /// <summary>
        /// Whether the icon of <paramref name="ghostPid"/> has been hidden, on every look, for
        /// <see cref="HiddenIconGapSeconds"/>. The first hidden look only starts the time, so one
        /// long frame is never enough.
        /// </summary>
        internal static bool HiddenIconOutlastsGap(
            ref HiddenIconGap gap, uint ghostPid, bool hidden, float realtime)
        {
            if (!hidden)
            {
                gap = default(HiddenIconGap);
                return false;
            }
            if (gap.GhostPid != ghostPid)
            {
                gap = new HiddenIconGap { GhostPid = ghostPid, SinceRealtime = realtime };
                return false;
            }
            if (realtime - gap.SinceRealtime < HiddenIconGapSeconds)
                return false;
            // The focus leaves now; a later gap is timed on its own.
            gap = default(HiddenIconGap);
            return true;
        }

        /// <summary>Who moved the map focus. A move nothing else explains is the player's.</summary>
        internal static WatchMapFocusMove ClassifyMapFocusMove(
            bool seenBefore, bool focusChanged, bool playerHolds, bool lastFocusGone,
            bool activeVesselChanged, bool activeIsDrone, bool parsekMovedIt, bool onWatchedVessel)
        {
            if (!seenBefore)
                return WatchMapFocusMove.Baseline;
            if (!focusChanged)
                return WatchMapFocusMove.None;
            // Stock focuses the vessel it switches to, so the far watch's takeover moves the map too.
            if (playerHolds && !lastFocusGone && activeVesselChanged && activeIsDrone)
                return WatchMapFocusMove.TakenByDroneSwitch;
            if (onWatchedVessel)
                return WatchMapFocusMove.OntoWatched;
            if (lastFocusGone || activeVesselChanged || parsekMovedIt)
                return WatchMapFocusMove.Automatic;
            return WatchMapFocusMove.Player;
        }

        /// <summary>Whether the player holds the map focus after <paramref name="move"/>.</summary>
        internal static bool PlayerHoldsMapFocusAfter(bool playerHolds, WatchMapFocusMove move)
        {
            switch (move)
            {
                case WatchMapFocusMove.Player:
                    return true;
                case WatchMapFocusMove.OntoWatched:
                case WatchMapFocusMove.Automatic:
                    return false;
                default:
                    return playerHolds;
            }
        }

        /// <summary>The map vessel of the ship being watched: its own launch of a loop with several
        /// under way, else the recording's. 0 = none is watched, or it has none now.</summary>
        internal uint WatchedMapVesselPid
        {
            get
            {
                if (watchedRecordingIndex < 0)
                    return 0u;
                uint copy = watchedOverlapCycleIndex >= 0
                    ? GhostMapPresence.TryGetOverlapInstancePidForCycle(watchedRecordingIndex, watchedOverlapCycleIndex)
                    : 0u;
                return copy != 0u ? copy : GhostMapPresence.GetGhostVesselPidForRecording(watchedRecordingIndex);
            }
        }

        private void ResetMapFocusHold()
        {
            playerHoldsMapFocus = false;
            mapFocusSeen = false;
            lastSeenMapFocus = null;
        }

        /// <summary>
        /// A watch that ends inside a rewatch visit (the wreck hold after a crash) keeps the focus
        /// state: the jump to the mission's next ship reads it (<see cref="TrackPlayerMapFocus"/>
        /// there also judges a move made in between). A fresh watch entry clears it.
        /// </summary>
        private void EndMapFocusHoldOnReset()
        {
            bool inRewatch = !ReferenceEquals(host, null) && host.IsRewatchForWatch;
            if (!ShouldKeepMapFocusHoldOnReset(inRewatch, exitingForWatchSwitch))
            {
                ResetMapFocusHold();
                return;
            }
            if (playerHoldsMapFocus)
                ParsekLog.Info("GhostMap",
                    "Map focus stays the player's after the watch's end: the rewatch goes on to its next ship");
        }

        internal static bool ShouldKeepMapFocusHoldOnReset(bool inRewatch, bool exitingForSwitch) =>
            inRewatch && !exitingForSwitch;

        /// <summary>
        /// One look at the map focus: each watch frame with the map open, and right before a
        /// hand-over ends the old segment. Answers whether the player holds the focus.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TrackPlayerMapFocus()
        {
            PlanetariumCamera camera = MapView.MapIsEnabled ? PlanetariumCamera.fetch : null;
            if (camera == null)
            {
                ResetMapFocusHold();
                return false;
            }
            MapObject focus = camera.target;
            Vessel active = GetActiveVesselSafe();
            uint activePid = active != null ? active.persistentId : 0u;
            bool activeIsDrone = active != null && CameraDroneIdentity.IsDrone(active.persistentId, active.id);
            uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(watchedRecordingIndex);
            Vessel focusVessel = focus != null ? focus.vessel : null;
            bool onWatched = focusVessel != null
                && ((ghostPid != 0 && focusVessel.persistentId == ghostPid)
                    || (activeIsDrone && ReferenceEquals(focusVessel, active)));
            int automaticMoves = GhostMapPresence.AutomaticMapFocusMoves;
            WatchMapFocusMove move = ClassifyMapFocusMove(
                seenBefore: mapFocusSeen,
                focusChanged: !ReferenceEquals(focus, lastSeenMapFocus),
                playerHolds: playerHoldsMapFocus,
                lastFocusGone: IsMapFocusGone(lastSeenMapFocus, lastSeenMapFocusIsVessel),
                activeVesselChanged: activePid != lastSeenMapFocusActivePid,
                activeIsDrone: activeIsDrone,
                parsekMovedIt: automaticMoves != lastSeenAutomaticMapFocusMoves,
                onWatchedVessel: onWatched);
            if (move == WatchMapFocusMove.TakenByDroneSwitch)
            {
                MapCameraZoom.SetTargetKeepingZoom(camera, lastSeenMapFocus, "player-focus-put-back");
                focus = camera.target;
                ParsekLog.Info("GhostMap", string.Format(CultureInfo.InvariantCulture,
                    "Map focus put back on the player's pick '{0}' after the camera drone's switch (recIndex={1})",
                    DescribeMapObject(focus), watchedRecordingIndex));
            }
            bool holds = PlayerHoldsMapFocusAfter(playerHoldsMapFocus, move);
            if (holds != playerHoldsMapFocus || move == WatchMapFocusMove.Player)
                ParsekLog.Info("GhostMap", string.Format(CultureInfo.InvariantCulture,
                    "Map focus is {0} now: move={1} focus='{2}' (recIndex={3} restorePending={4})",
                    holds ? "the player's" : "the watch's", move, DescribeMapObject(focus),
                    watchedRecordingIndex, pendingMapFocusRestore));
            playerHoldsMapFocus = holds;
            mapFocusSeen = true;
            lastSeenMapFocus = focus;
            lastSeenMapFocusIsVessel = focus != null && focus.vessel != null;
            lastSeenMapFocusActivePid = activePid;
            lastSeenAutomaticMapFocusMoves = automaticMoves;
            return holds;
        }

        /// <summary>The object the map was focused on no longer exists (a vessel that died or was removed).</summary>
        private static bool IsMapFocusGone(MapObject focus, bool wasVessel)
        {
            if (focus == null)
                return true;
            return wasVessel && (focus.vessel == null || focus.vessel.state == Vessel.State.DEAD);
        }

        /// <summary>
        /// The watch went on to another ghost by itself: the map focus the player held before the old
        /// watch ended (its reset drops the flag) stays the player's, so the restore the new watch
        /// arms is dropped instead of taking the map.
        /// </summary>
        internal void KeepMapFocusAcrossHandOver(bool playerHeld)
        {
            if (!playerHeld)
                return;
            playerHoldsMapFocus = true;
            ParsekLog.Info("GhostMap", string.Format(CultureInfo.InvariantCulture,
                "Map focus stays the player's across the hand-over to recIndex={0}", watchedRecordingIndex));
        }

        /// <summary>Drops a restore that is ready while the player holds the map focus. True when it did.</summary>
        internal bool DropMapFocusRestoreForPlayer(string ghostName)
        {
            if (!playerHoldsMapFocus)
                return false;
            pendingMapFocusRestore = false;
            ParsekLog.Info("GhostMap", string.Format(CultureInfo.InvariantCulture,
                "Map focus restore to watched ghost '{0}' dropped: the player focused something else (recIndex={1})",
                ghostName, watchedRecordingIndex));
            return true;
        }
    }
}
