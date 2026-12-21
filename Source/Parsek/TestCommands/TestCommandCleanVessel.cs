using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What one completion poll of a cleaned vessel concludes.</summary>
    internal enum CleanVesselPollAction
    {
        NotYet,
        Ok,
        NotRecovered,
        NotRemoved,
        ReturnedToMenu,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>CleanVessel</c> seam verb (todo
    /// ABANDONED-STAGE-REFLY-RECOVERY-LANE): recover a named NON-active, UNLOADED vessel on the
    /// home world in FLIGHT through stock's own auto-clean, <c>Vessel.Clean(string)</c>, the
    /// call <c>Vessel.Update</c> makes for an unloaded vessel <c>FlightState</c> marked
    /// <c>SetAutoClean</c> (debris landed at the Space Center or a stock launch site). It is the
    /// one recovery a player's game makes in FLIGHT for a vessel other than the active one, so
    /// it is the only one that can run while a Re-Fly session is live (the post-flight,
    /// Tracking Station and Space Center recoveries all need the flight to end, which
    /// concludes the session first), and, unlike kRPC's <c>Vessel.Recover()</c>, it does not
    /// need the vessel landed.
    ///
    /// <para>Stock order (decompiled KSP 1.12.5): <c>Vessel.Clean</c> hands to
    /// <c>ProtoVessel.Clean</c>, which, for a vessel whose reference body is the home world,
    /// fires <c>GameEvents.onVesselRecovered(pv, true)</c> (stock's <c>quick</c> flag TRUE, so
    /// no recovery dialog opens), removes the proto vessel from <c>FlightState</c> and destroys
    /// the vessel's game object, all inside the call. Away from the home world it only
    /// removes the vessel, with no recovery event, so the verb refuses that. A LOADED vessel
    /// is unloaded first and the active vessel is left alone; the verb refuses both, so it
    /// only ever does what the auto-clean does.</para>
    ///
    /// <para>Grammar: <c>cmd=CleanVessel pid=&lt;persistentId&gt; guid=&lt;launch guid&gt;</c>,
    /// issued in FLIGHT. Both args REQUIRED: a <c>persistentId</c> is craft-baked, so the
    /// vessel is identified by the pid AND its launch guid (<c>Vessel.id</c>, any
    /// <c>Guid</c> format), never by the pid alone. TWO-PHASE, RequiresFlight, default 60 s
    /// budget: the clean runs at dispatch, and the completion answers OK once
    /// <c>onVesselRecovered</c> was observed for that launch, the vessel is gone from
    /// <c>FlightGlobals.Vessels</c> and <see cref="SettleFrames"/> have passed (Parsek's own
    /// recovery handler runs inside the event).</para>
    /// </summary>
    internal static class TestCommandCleanVessel
    {
        internal const string Verb = "CleanVessel";
        internal const string PidKey = "pid";
        internal const string GuidKey = "guid";

        /// <summary>The reason string stock's clean logs with.</summary>
        internal const string CleanReason = "Parsek test seam CleanVessel";

        internal const string PidArgMissingReason = "cleanvessel-pid-arg-missing";
        internal const string PidArgInvalidReason = "cleanvessel-pid-arg-invalid";
        internal const string GuidArgMissingReason = "cleanvessel-guid-arg-missing";
        internal const string GuidArgInvalidReason = "cleanvessel-guid-arg-invalid";
        internal const string TargetIsGhostReason = "cleanvessel-target-is-ghost";
        internal const string VesselNotFoundReason = "cleanvessel-vessel-not-found";
        internal const string LaunchMismatchReason = "cleanvessel-launch-mismatch";
        internal const string TargetIsDroneReason = "cleanvessel-target-is-drone";
        internal const string TargetIsActiveReason = "cleanvessel-target-is-active";
        internal const string TargetLoadedReason = "cleanvessel-target-loaded";
        internal const string NotHomeWorldReason = "cleanvessel-not-home-world";

        // Post-clean ERROR terminals.
        internal const string NotRecoveredReason = "cleanvessel-not-recovered";
        internal const string NotRemovedReason = "cleanvessel-not-removed";
        internal const string ReturnedToMenuReason = "cleanvessel-returned-to-menu";
        internal const string TimeoutReason = "cleanvessel-timeout";

        /// <summary>The REJECTED vocabulary, in gate order. hlib.CLEANVESSEL_REASONS mirrors
        /// it (CleanVesselSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "cleanvessel-pid-arg-missing",
            "cleanvessel-pid-arg-invalid",
            "cleanvessel-guid-arg-missing",
            "cleanvessel-guid-arg-invalid",
            "cleanvessel-target-is-ghost",
            "cleanvessel-vessel-not-found",
            "cleanvessel-launch-mismatch",
            "cleanvessel-target-is-drone",
            "cleanvessel-target-is-active",
            "cleanvessel-target-loaded",
            "cleanvessel-not-home-world",
        };

        /// <summary>The post-clean ERROR vocabulary.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "cleanvessel-not-recovered",
            "cleanvessel-not-removed",
            "cleanvessel-returned-to-menu",
            "cleanvessel-timeout",
        };

        /// <summary>Frames the seam waits, after the clean, for <c>onVesselRecovered</c>.
        /// Stock fires it inside the call, so this only bounds a clean that fired nothing.</summary>
        internal const int RecoverWaitFrames = 30;

        /// <summary>Frames the seam waits, after the recovery, for the vessel to leave
        /// <c>FlightGlobals.Vessels</c> (stock destroys it inside the call).</summary>
        internal const int RemoveWaitFrames = 30;

        /// <summary>Frames after the observed recovery before OK.</summary>
        internal const int SettleFrames = 2;

        /// <summary>Parses <c>pid=</c> (invariant, ASCII decimal uint, nonzero); returns
        /// null on success or the refusal reason. Recover's parse, with this verb's tokens.</summary>
        internal static string ParsePid(string raw, out uint pid)
        {
            pid = 0;
            if (string.IsNullOrEmpty(raw))
                return PidArgMissingReason;
            if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out uint parsed)
                || parsed == 0)
                return PidArgInvalidReason;
            pid = parsed;
            return null;
        }

        /// <summary>Parses <c>guid=</c>: any <see cref="Guid"/> format, not the empty guid;
        /// returns null on success or the refusal reason.</summary>
        internal static string ParseGuid(string raw, out Guid guid)
        {
            guid = Guid.Empty;
            if (string.IsNullOrEmpty(raw))
                return GuidArgMissingReason;
            if (raw.Trim().Length != raw.Length
                || !Guid.TryParse(raw, out Guid parsed)
                || parsed == Guid.Empty)
                return GuidArgInvalidReason;
            guid = parsed;
            return null;
        }

        /// <summary>
        /// The pre-clean gate, decided at dispatch before any side effect. Returns null to
        /// clean. <paramref name="pidFound"/> is a real (non-ghost) vessel with the pid;
        /// <paramref name="guidMatches"/> is that vessel's launch guid equal to the arg.
        /// </summary>
        internal static string DecideGate(
            bool isGhost, bool pidFound, bool guidMatches, bool isDrone, bool isActive,
            bool loaded, bool onHomeWorld)
        {
            if (!pidFound)
                return isGhost ? TargetIsGhostReason : VesselNotFoundReason;
            if (!guidMatches) return LaunchMismatchReason;
            if (isDrone) return TargetIsDroneReason;
            if (isActive) return TargetIsActiveReason;
            if (loaded) return TargetLoadedReason;
            if (!onHomeWorld) return NotHomeWorldReason;
            return null;
        }

        /// <summary>
        /// One completion poll after the clean. A MAINMENU scene is a fast failure. OK needs
        /// the recovery observed, the vessel gone, <see cref="SettleFrames"/> since the
        /// recovery and a FLIGHT scene with a game loaded.
        /// </summary>
        internal static CleanVesselPollAction DecidePoll(
            TestCommandScene scene, bool gameLoaded, int framesSinceClean,
            bool recoveredObserved, int framesSinceRecovered, bool vesselStillPresent, bool expired)
        {
            if (scene == TestCommandScene.MainMenu)
                return CleanVesselPollAction.ReturnedToMenu;
            if (!recoveredObserved)
                return expired || framesSinceClean >= RecoverWaitFrames
                    ? CleanVesselPollAction.NotRecovered
                    : CleanVesselPollAction.NotYet;
            if (vesselStillPresent)
                return expired || framesSinceRecovered >= RemoveWaitFrames
                    ? CleanVesselPollAction.NotRemoved
                    : CleanVesselPollAction.NotYet;
            if (expired) return CleanVesselPollAction.Timeout;
            if (scene != TestCommandScene.Flight || !gameLoaded)
                return CleanVesselPollAction.NotYet;
            return framesSinceRecovered >= SettleFrames
                ? CleanVesselPollAction.Ok
                : CleanVesselPollAction.NotYet;
        }

        /// <summary>The launch guid as the wire and the logs carry it ("N" form).</summary>
        internal static string FormatGuid(Guid guid)
        {
            return guid.ToString("N", CultureInfo.InvariantCulture);
        }

        /// <summary>The OK payload: <c>pid= guid= vessel= situation= recovered=true quick=
        /// ut=</c> (<c>ut</c> the recovery UT).</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(
            uint pid, Guid guid, string vesselName, string situation, bool quick, double recoveryUT)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("guid", FormatGuid(guid)),
                new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty),
                new KeyValuePair<string, string>("situation", situation ?? string.Empty),
                new KeyValuePair<string, string>("recovered", "true"),
                new KeyValuePair<string, string>("quick", quick ? "true" : "false"),
                new KeyValuePair<string, string>("ut", recoveryUT.ToString("F1", ic)),
            };
        }

        /// <summary>The grep-stable line written just before stock's clean runs.</summary>
        internal static string FormatCleaningLine(
            uint pid, Guid guid, string vesselName, string situation, string body,
            double altitude, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "cleanvessel cleaning pid=" + pid.ToString(ic)
                + " guid=" + FormatGuid(guid)
                + " vessel=" + (vesselName ?? string.Empty)
                + " situation=" + (situation ?? string.Empty)
                + " body=" + (body ?? string.Empty)
                + " altitude=" + altitude.ToString("F0", ic)
                + " ut=" + ut.ToString("F1", ic);
        }

        /// <summary>The grep-stable recovery read-back line.</summary>
        internal static string FormatObservedLine(uint pid, Guid guid, string vesselName, bool quick)
        {
            return "cleanvessel observed onVesselRecovered pid=" + pid.ToString(CultureInfo.InvariantCulture)
                + " guid=" + FormatGuid(guid)
                + " vessel=" + (vesselName ?? string.Empty)
                + " quick=" + (quick ? "true" : "false");
        }

        /// <summary>The grep-stable completion line.</summary>
        internal static string FormatCompleteLine(
            uint pid, Guid guid, string vesselName, bool quick, double elapsed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "cleanvessel complete pid=" + pid.ToString(ic)
                + " guid=" + FormatGuid(guid)
                + " vessel=" + (vesselName ?? string.Empty)
                + " quick=" + (quick ? "true" : "false")
                + " elapsed=" + elapsed.ToString("F1", ic) + "s";
        }

        /// <summary>The grep-stable refusal / failure line (<c>rejected</c> or <c>error</c>).</summary>
        internal static string FormatTerminalLine(
            bool rejected, string reason, uint pid, string detail, double elapsed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "cleanvessel " + (rejected ? "rejected" : "error")
                + " reason=" + (reason ?? string.Empty)
                + " pid=" + pid.ToString(ic)
                + (string.IsNullOrEmpty(detail) ? string.Empty : " " + detail)
                + " elapsed=" + elapsed.ToString("F1", ic) + "s";
        }
    }
}
