using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>Where a started <c>TrackingStationWarpToSpawn</c> stands between polls.</summary>
    internal enum TsWarpPhase
    {
        /// <summary>The ghost's icon was clicked; waiting for Parsek's popup.</summary>
        Opening,
        /// <summary>Warp to Spawn was pressed; waiting for the ship and stock's selection.</summary>
        Pressed,
    }

    /// <summary>What one completion poll of a started <c>TrackingStationWarpToSpawn</c> does.</summary>
    internal enum TsWarpPollAction
    {
        NotYet,
        PopupNotOpened,
        ButtonGreyed,
        Press,
        NotSpawned,
        NotSelected,
        Ok,
        LeftTrackingStation,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>TrackingStationWarpToSpawn</c> seam verb: the player
    /// clicks a ghost's icon in the Tracking Station and presses <c>Warp to Spawn</c> in
    /// Parsek's popup, issued IN the Tracking Station (<c>GoToTrackingStation</c> before it).
    ///
    /// <para>The applier calls stock's own icon click handler
    /// (<c>SpaceTracking.onVesselIconClick</c>), waits for <c>ParsekTrackingStation</c> to open
    /// its popup for that ghost, reads the popup button's own enabled condition (a greyed button
    /// is not pressed: the late REJECTED <c>tswarp-button-greyed</c>) and runs the button's own
    /// callback. The spawn and the selection are Parsek's: the seam only reads them.</para>
    ///
    /// <para>Grammar: <c>cmd=TrackingStationWarpToSpawn rec=&lt;recordingId&gt;</c>, the recording
    /// whose ghost is clicked. TWO-PHASE, RequiresGameLoaded, default budget (the button jumps
    /// the clock in one step, no scene change).</para>
    ///
    /// <para>OK once the recording's ship is in the world and is the Tracking Station's selected
    /// vessel: <c>rec= ghostPid= promisedUT= landedUT= onTime= pid= vessel= selected=true
    /// fly=</c>. <c>promisedUT=</c> is the recording's end, which the button's label counts down
    /// to; <c>landedUT=</c> is the clock right after the press.</para>
    /// </summary>
    internal static class TestCommandTrackingStationWarpToSpawn
    {
        internal const string Verb = "TrackingStationWarpToSpawn";
        internal const string RecKey = "rec";

        internal const string RecArgMissingReason = "tswarp-rec-arg-missing";
        internal const string WrongSceneReason = "tswarp-wrong-scene";
        internal const string RecordingNotFoundReason = "tswarp-recording-not-found";
        internal const string NoGhostReason = "tswarp-no-ghost";
        internal const string ClickUnavailableReason = "tswarp-click-unavailable";
        // Decided by the poll, before any press: the late REJECTED of tsterminate-button-locked.
        internal const string ButtonGreyedReason = "tswarp-button-greyed";

        internal const string PopupNotOpenedReason = "tswarp-popup-not-opened";
        internal const string NotSpawnedReason = "tswarp-not-spawned";
        internal const string NotSelectedReason = "tswarp-not-selected";
        internal const string LeftTrackingStationReason = "tswarp-left-tracking-station";
        internal const string TimeoutReason = "tswarp-timeout";

        /// <summary>The REJECTED vocabulary, in gate order. hlib.TSWARP_REASONS mirrors it
        /// (TrackingStationWarpToSpawnSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "tswarp-rec-arg-missing",
            "tswarp-wrong-scene",
            "tswarp-recording-not-found",
            "tswarp-no-ghost",
            "tswarp-click-unavailable",
            "tswarp-button-greyed",
        };

        /// <summary>The ERROR vocabulary. hlib.TSWARP_ERROR_REASONS mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "tswarp-popup-not-opened",
            "tswarp-not-spawned",
            "tswarp-not-selected",
            "tswarp-left-tracking-station",
            "tswarp-timeout",
        };

        /// <summary>Frames the popup has to open after the icon click.</summary>
        internal const int PopupWaitFrames = 120;

        /// <summary>Frames after the press before the OK, so Parsek's next Tracking Station
        /// ticks are behind it.</summary>
        internal const int SpawnSettleFrames = 5;

        /// <summary>Frames after the press by which the ship must be there and selected
        /// (Parsek retries the selection for 20 seconds).</summary>
        internal const int SpawnWaitFrames = 1500;

        /// <summary>How far the clock may stand from the promised UT right after the press.
        /// The jump sets the clock to the recording's end, so the difference is rounding.</summary>
        internal const double OnTimeToleranceSeconds = 0.05;

        /// <summary>Null, or the refusal of a missing <c>rec=</c>.</summary>
        internal static string ParseRec(string raw)
            => string.IsNullOrWhiteSpace(raw) ? RecArgMissingReason : null;

        /// <summary>The gate decided at dispatch, before any side effect. Null to proceed.</summary>
        internal static string DecideGate(TestCommandScene scene, bool trackingStationUp,
            bool recordingFound, bool ghostFound, bool clickAvailable)
        {
            if (scene != TestCommandScene.TrackingStation || !trackingStationUp) return WrongSceneReason;
            if (!recordingFound) return RecordingNotFoundReason;
            if (!ghostFound) return NoGhostReason;
            if (!clickAvailable) return ClickUnavailableReason;
            return null;
        }

        /// <summary>One completion poll.</summary>
        internal static TsWarpPollAction DecidePoll(TsWarpPhase phase, bool inTrackingStation,
            int framesInPhase, bool popupOpenForGhost, bool buttonFound, bool buttonEnabled,
            bool shipFound, bool shipSelected, bool expired)
        {
            if (!inTrackingStation) return TsWarpPollAction.LeftTrackingStation;
            if (expired) return TsWarpPollAction.Timeout;
            if (phase == TsWarpPhase.Opening)
            {
                if (!popupOpenForGhost || !buttonFound)
                    return framesInPhase >= PopupWaitFrames
                        ? TsWarpPollAction.PopupNotOpened
                        : TsWarpPollAction.NotYet;
                return buttonEnabled ? TsWarpPollAction.Press : TsWarpPollAction.ButtonGreyed;
            }

            if (shipFound && shipSelected && framesInPhase >= SpawnSettleFrames)
                return TsWarpPollAction.Ok;
            if (framesInPhase < SpawnWaitFrames) return TsWarpPollAction.NotYet;
            return shipFound ? TsWarpPollAction.NotSelected : TsWarpPollAction.NotSpawned;
        }

        /// <summary>Whether the clock stood at the promised UT right after the press.</summary>
        internal static bool IsOnTime(double promisedUT, double landedUT)
            => Math.Abs(landedUT - promisedUT) <= OnTimeToleranceSeconds;

        private static string Ut(double ut) => ut.ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>The OK payload, in wire order.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(string recId, uint ghostPid,
            double promisedUT, double landedUT, uint pid, string vesselName, bool flyLive)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("rec", recId ?? string.Empty),
                new KeyValuePair<string, string>("ghostPid", ghostPid.ToString(ic)),
                new KeyValuePair<string, string>("promisedUT", Ut(promisedUT)),
                new KeyValuePair<string, string>("landedUT", Ut(landedUT)),
                new KeyValuePair<string, string>("onTime", IsOnTime(promisedUT, landedUT) ? "true" : "false"),
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty),
                new KeyValuePair<string, string>("selected", "true"),
                new KeyValuePair<string, string>("fly", flyLive ? "true" : "false"),
            };
        }

        /// <summary>The grep-stable press line. <paramref name="label"/> is the button's text.</summary>
        internal static string FormatPressedLine(string recId, uint ghostPid, string label,
            double ut, double promisedUT)
            => "tswarp pressed rec=" + (recId ?? string.Empty)
                + " ghostPid=" + ghostPid.ToString(CultureInfo.InvariantCulture)
                + " label='" + (label ?? string.Empty) + "'"
                + " ut=" + Ut(ut) + " promisedUT=" + Ut(promisedUT);

        /// <summary>The grep-stable completion line: <c>tswarp complete</c> and the payload.</summary>
        internal static string FormatCompleteLine(List<KeyValuePair<string, string>> payload)
        {
            var parts = new List<string> { "tswarp complete" };
            if (payload != null)
                for (int i = 0; i < payload.Count; i++)
                    parts.Add(payload[i].Key + "=" + payload[i].Value);
            return string.Join(" ", parts.ToArray());
        }
    }
}
