using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>Where a started <c>TrackingStationTerminate</c> stands between polls.</summary>
    internal enum TsTerminatePhase
    {
        /// <summary>Selecting the vessel in the Tracking Station list (SetVessel).</summary>
        Selecting,
        /// <summary>The Delete button was pressed; waiting for stock's confirm popup.</summary>
        Confirming,
        /// <summary>The confirm was pressed; waiting for the vessel to be gone.</summary>
        Terminated,
    }

    /// <summary>What one completion poll of a started <c>TrackingStationTerminate</c> does.</summary>
    internal enum TsTerminatePollAction
    {
        NotYet,
        SelectVessel,
        SelectFailed,
        PressDelete,
        ButtonLocked,
        AnswerConfirm,
        ConfirmNotFound,
        NotRemoved,
        Ok,
        LeftTrackingStation,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>TrackingStationTerminate</c> seam verb: a player
    /// terminates a ship in the Tracking Station (select it, press Delete, confirm), issued
    /// IN the Tracking Station (<c>GoToTrackingStation</c> before it,
    /// <c>LeaveTrackingStation</c> after it).
    ///
    /// <para>Stock order (decompiled KSP 1.12.5): <c>SpaceTracking.SetVessel(v, true)</c>
    /// unlocks <c>DeleteButton</c> only for an owned vessel that is NOT recoverable, when
    /// <c>Parameters.TrackingStation.CanAbortVessel</c> (a recoverable one gets Recover
    /// instead). Its listener <c>BtnOnClick_DeleteSelectedVessel</c> spawns the
    /// <c>TerminateMission</c> dialog, whose confirm button's callback is
    /// <c>OnVesselDeleteConfirm</c>: <c>GameEvents.onVesselTerminated.Fire(protoVessel)</c>,
    /// deselect, <c>ProtoCrewMember.StartRespawnPeriod</c> for every kerbal aboard, destroy,
    /// save <c>persistent</c>. Stock charges no funds and no reputation there. An unowned
    /// object gets the <c>StopTrackingObject</c> dialog instead, which this verb refuses.</para>
    ///
    /// <para>Grammar: <c>cmd=TrackingStationTerminate pid=&lt;persistentId&gt;</c>. TWO-PHASE,
    /// RequiresGameLoaded, default budget (no scene change).</para>
    /// </summary>
    internal static class TestCommandTrackingStationTerminate
    {
        internal const string Verb = "TrackingStationTerminate";
        internal const string PidKey = "pid";

        internal const string PidArgMissingReason = "tsterminate-pid-arg-missing";
        internal const string PidArgInvalidReason = "tsterminate-pid-arg-invalid";
        internal const string WrongSceneReason = "tsterminate-wrong-scene";
        internal const string TargetIsGhostReason = "tsterminate-target-is-ghost";
        internal const string VesselNotFoundReason = "tsterminate-vessel-not-found";
        internal const string NotOwnedReason = "tsterminate-not-owned";
        // Decided by the poll, after the select and before any press: the late REJECTED of
        // tsrecover-button-locked.
        internal const string ButtonLockedReason = "tsterminate-button-locked";

        internal const string SelectFailedReason = "tsterminate-select-failed";
        internal const string ConfirmNotFoundReason = "tsterminate-confirm-not-found";
        internal const string NotTerminatedReason = "tsterminate-not-terminated";
        internal const string NotRemovedReason = "tsterminate-not-removed";
        internal const string LeftTrackingStationReason = "tsterminate-left-tracking-station";
        internal const string TimeoutReason = "tsterminate-timeout";

        /// <summary>The REJECTED vocabulary, in gate order. hlib.TSTERMINATE_REASONS mirrors
        /// it (TrackingStationTerminateSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "tsterminate-pid-arg-missing",
            "tsterminate-pid-arg-invalid",
            "tsterminate-wrong-scene",
            "tsterminate-target-is-ghost",
            "tsterminate-vessel-not-found",
            "tsterminate-not-owned",
            "tsterminate-button-locked",
        };

        /// <summary>The ERROR vocabulary. hlib.TSTERMINATE_ERROR_REASONS mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "tsterminate-select-failed",
            "tsterminate-confirm-not-found",
            "tsterminate-not-terminated",
            "tsterminate-not-removed",
            "tsterminate-left-tracking-station",
            "tsterminate-timeout",
        };

        /// <summary>The stock confirm popup's <c>MultiOptionDialog</c> name.</summary>
        internal const string ConfirmDialogName = "TerminateMission";

        /// <summary>The stock method the confirm button's callback is; the button is
        /// identified by it rather than by position or by its localized label.</summary>
        internal const string ConfirmCallbackMethodName = "OnVesselDeleteConfirm";

        /// <summary>Frames the seam retries <c>SetVessel</c> (stock drops a second call in one
        /// frame) before it gives up.</summary>
        internal const int SelectRetryFrames = 30;

        /// <summary>Frames the seam waits for the confirm popup after the Delete press.</summary>
        internal const int ConfirmWaitFrames = 30;

        /// <summary>Frames after the confirm before the OK, so stock's list rebuild and Parsek's
        /// next Tracking Station tick are behind it.</summary>
        internal const int RemovedSettleFrames = 5;

        /// <summary>Frames after the confirm by which the vessel must be gone.</summary>
        internal const int RemovedWaitFrames = 60;

        /// <summary>Parses <c>pid=</c> (invariant, ASCII decimal uint, nonzero); returns null on
        /// success or the refusal reason.</summary>
        internal static string ParsePid(string raw, out uint pid)
        {
            pid = 0;
            if (string.IsNullOrEmpty(raw)) return PidArgMissingReason;
            if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out uint parsed)
                || parsed == 0)
                return PidArgInvalidReason;
            pid = parsed;
            return null;
        }

        /// <summary>The gate decided at dispatch, before any side effect. Null to proceed.</summary>
        internal static string DecideGate(
            TestCommandScene scene, bool trackingStationUp, bool isGhost, bool vesselFound, bool isOwned)
        {
            if (scene != TestCommandScene.TrackingStation || !trackingStationUp) return WrongSceneReason;
            if (isGhost) return TargetIsGhostReason;
            if (!vesselFound) return VesselNotFoundReason;
            if (!isOwned) return NotOwnedReason;
            return null;
        }

        /// <summary>One completion poll.</summary>
        internal static TsTerminatePollAction DecidePoll(
            TsTerminatePhase phase, bool inTrackingStation, int framesInPhase, bool vesselSelected,
            bool deleteButtonInteractable, bool confirmPopupFound, bool vesselPresent, bool expired)
        {
            if (!inTrackingStation) return TsTerminatePollAction.LeftTrackingStation;
            if (expired) return TsTerminatePollAction.Timeout;
            switch (phase)
            {
                case TsTerminatePhase.Selecting:
                    if (!vesselSelected)
                        return framesInPhase >= SelectRetryFrames
                            ? TsTerminatePollAction.SelectFailed
                            : TsTerminatePollAction.SelectVessel;
                    return deleteButtonInteractable
                        ? TsTerminatePollAction.PressDelete
                        : TsTerminatePollAction.ButtonLocked;

                case TsTerminatePhase.Confirming:
                    if (confirmPopupFound) return TsTerminatePollAction.AnswerConfirm;
                    return framesInPhase >= ConfirmWaitFrames
                        ? TsTerminatePollAction.ConfirmNotFound
                        : TsTerminatePollAction.NotYet;

                case TsTerminatePhase.Terminated:
                    if (vesselPresent)
                        return framesInPhase >= RemovedWaitFrames
                            ? TsTerminatePollAction.NotRemoved
                            : TsTerminatePollAction.NotYet;
                    return framesInPhase >= RemovedSettleFrames
                        ? TsTerminatePollAction.Ok
                        : TsTerminatePollAction.NotYet;
            }
            return TsTerminatePollAction.NotYet;
        }

        /// <summary>The OK payload: <c>pid= vessel= crew= terminated=true ut=</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(
            uint pid, string vesselName, int crew, double terminateUT)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty),
                new KeyValuePair<string, string>("crew", crew.ToString(ic)),
                new KeyValuePair<string, string>("terminated", "true"),
                new KeyValuePair<string, string>("ut", terminateUT.ToString("R", ic)),
            };
        }

        /// <summary>The grep-stable Delete-press line.</summary>
        internal static string FormatPressedLine(uint pid, string vesselName, string situation, int crew, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "tsterminate pressed pid=" + pid.ToString(ic)
                + " vessel=" + (vesselName ?? string.Empty)
                + " situation=" + (situation ?? string.Empty)
                + " crew=" + crew.ToString(ic)
                + " ut=" + ut.ToString("F1", ic);
        }

        /// <summary>The grep-stable completion line. <paramref name="crewStatus"/> is each
        /// kerbal who was aboard with his stock roster status after the terminate.</summary>
        internal static string FormatCompleteLine(
            uint pid, string vesselName, double terminateUT, string crewStatus, double elapsed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "tsterminate complete pid=" + pid.ToString(ic)
                + " vessel=" + (vesselName ?? string.Empty)
                + " ut=" + terminateUT.ToString("F1", ic)
                + " crew=[" + (crewStatus ?? string.Empty) + "]"
                + " elapsed=" + elapsed.ToString("F1", ic) + "s";
        }

        /// <summary>One kerbal of the completion line: <c>name:Missing@respawnUT</c>.</summary>
        internal static string FormatCrewStatus(string name, string rosterStatus, double respawnUT)
        {
            return (name ?? string.Empty) + ":" + (rosterStatus ?? string.Empty)
                + "@" + respawnUT.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
