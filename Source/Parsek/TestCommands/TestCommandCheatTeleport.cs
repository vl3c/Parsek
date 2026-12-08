using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What one poll of a pending <c>CheatTeleport confirm=1</c> does.</summary>
    internal enum CheatTeleportPollAction
    {
        NotYet = 0,
        Ok,
        EntryRefused,
        EntryFailed,
        ReplayFailed,
        ReturnedToMenu,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>CheatTeleport</c> verb: a player's Set Orbit teleport
    /// from the stock Alt+F12 cheat menu, driven through the teleport test mode's own player
    /// scope and intercept (docs/dev/design-teleport-test-mode.md 4), so the confirm dialog
    /// opens exactly as for the button; <c>confirm=1</c> then presses the dialog's Teleport
    /// button (its own callback) and the step holds until the replay after the entry reload ran.
    /// <para><b>Grammar.</b> <c>cmd=CheatTeleport op=orbit body=&lt;body name&gt; sma=&lt;m&gt;
    /// [confirm=0|1]</c>, in FLIGHT. <c>op=orbit</c> is the Set Orbit page with eccentricity,
    /// inclination and the angles 0: a circular equatorial orbit of semi-major axis
    /// <c>sma</c> around <c>body</c> (above its surface and atmosphere).
    /// <c>confirm</c> defaults to 0.</para>
    /// <para><b>Answer.</b> <c>confirm=0</c>: SINGLE-PHASE, OK <c>op= body= sma= dialog=shown
    /// confirmed=false</c> with the dialog left open. <c>confirm=1</c>: TWO-PHASE, OK
    /// <c>op= body= sma= dialog=shown confirmed=true outcome=replayed vessel= ut=</c> once the
    /// replay ran in the reloaded flight (off the timeline). REJECTED for a bad arg, no active
    /// vessel, an unknown body, an orbit under the surface or atmosphere, a refusal at the
    /// intercept (<c>cheatteleport-refused</c>, rule 7) and a call stock ran itself
    /// (<c>cheatteleport-not-intercepted</c>: Parsek is inert here, e.g. already off the
    /// timeline). ERROR for a missing dialog or button, a refusal or failure after the press,
    /// a replay that did not run, the main menu and the budget.</para>
    /// <para><b>Lines.</b> <c>cheatteleport intercepted:</c>, <c>cheatteleport confirm pressed:</c>,
    /// <c>cheatteleport complete:</c> / <c>cheatteleport failed:</c> on the seam's tag.</para>
    /// </summary>
    internal static class TestCommandCheatTeleport
    {
        internal const string Verb = "CheatTeleport";
        internal const string OpKey = "op";
        internal const string BodyKey = "body";
        internal const string SmaKey = "sma";
        internal const string ConfirmKey = "confirm";
        internal const string OrbitOp = "orbit";

        /// <summary>The scope label the seam opens (the Set Orbit button's, marked as the seam's).</summary>
        internal const string ScopeLabel = "Set Orbit button (seam)";

        /// <summary>
        /// Seconds the confirmed step may hold: the return save's write, the reload's flight
        /// start, stock's PostInit and the unpack wait (at most 10 s). Rewatch's size; unmeasured.
        /// </summary>
        internal const double BudgetSeconds = 240.0;

        internal const string OpArgMissingReason = "cheatteleport-op-arg-missing";
        internal const string OpArgInvalidReason = "cheatteleport-op-arg-invalid";
        internal const string BodyArgMissingReason = "cheatteleport-body-arg-missing";
        internal const string SmaArgMissingReason = "cheatteleport-sma-arg-missing";
        internal const string SmaArgInvalidReason = "cheatteleport-sma-arg-invalid";
        internal const string ConfirmArgInvalidReason = "cheatteleport-confirm-arg-invalid";
        internal const string NoActiveVesselReason = "cheatteleport-no-active-vessel";
        internal const string BodyNotFoundReason = "cheatteleport-body-not-found";
        internal const string SmaBelowSurfaceReason = "cheatteleport-sma-below-surface";
        internal const string RefusedReason = "cheatteleport-refused";
        internal const string NotInterceptedReason = "cheatteleport-not-intercepted";

        // Literal, in order: hlib's CHEATTELEPORT_REASONS mirrors this array
        // (CheatTeleportSourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "cheatteleport-op-arg-missing", "cheatteleport-op-arg-invalid",
            "cheatteleport-body-arg-missing", "cheatteleport-sma-arg-missing",
            "cheatteleport-sma-arg-invalid", "cheatteleport-confirm-arg-invalid",
            "cheatteleport-no-active-vessel", "cheatteleport-body-not-found",
            "cheatteleport-sma-below-surface", "cheatteleport-refused",
            "cheatteleport-not-intercepted",
        };

        internal const string DialogMissingReason = "cheatteleport-dialog-missing";
        internal const string EntryRefusedReason = "cheatteleport-entry-refused";
        internal const string EntryFailedReason = "cheatteleport-entry-failed";
        internal const string ReplayFailedReason = "cheatteleport-replay-failed";
        internal const string ReturnedToMenuReason = "cheatteleport-returned-to-menu";
        internal const string TimeoutReason = "cheatteleport-timeout";

        // Literal, in order: hlib's CHEATTELEPORT_ERROR_REASONS mirrors this array.
        internal static readonly string[] ErrorReasons =
        {
            "cheatteleport-dialog-missing", "cheatteleport-entry-refused",
            "cheatteleport-entry-failed", "cheatteleport-replay-failed",
            "cheatteleport-returned-to-menu", "cheatteleport-timeout",
        };

        /// <summary>Parses the args; null on success or the refusal reason.</summary>
        internal static string ParseArgs(string rawOp, string rawBody, string rawSma, string rawConfirm,
            out string body, out double sma, out bool confirm)
        {
            body = null;
            sma = 0.0;
            confirm = false;
            if (string.IsNullOrEmpty(rawOp)) return OpArgMissingReason;
            if (!string.Equals(rawOp, OrbitOp, StringComparison.Ordinal)) return OpArgInvalidReason;
            if (string.IsNullOrEmpty(rawBody) || rawBody.Trim().Length == 0) return BodyArgMissingReason;
            if (string.IsNullOrEmpty(rawSma)) return SmaArgMissingReason;
            double parsed;
            if (!double.TryParse(rawSma, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed <= 0.0)
                return SmaArgInvalidReason;
            bool parsedConfirm = false;
            if (rawConfirm != null)
            {
                if (rawConfirm == "1") parsedConfirm = true;
                else if (rawConfirm != "0") return ConfirmArgInvalidReason;
            }
            body = rawBody.Trim();
            sma = parsed;
            confirm = parsedConfirm;
            return null;
        }

        /// <summary>
        /// Pure: the orbit clears the body: its radius plus the atmosphere's depth (0 for an
        /// airless body) stays under <paramref name="sma"/> (a circular orbit's altitude is
        /// <c>sma - radius</c>).
        /// </summary>
        internal static bool OrbitClearsBody(double sma, double bodyRadius, double atmosphereDepth)
        {
            return sma > bodyRadius + Math.Max(0.0, atmosphereDepth);
        }

        /// <summary>
        /// Pure: what a poll of the confirmed step does. <paramref name="outcomeAdvanced"/> is
        /// whether the teleport test mode recorded an outcome since the press;
        /// <paramref name="outcome"/> is that outcome's token.
        /// </summary>
        internal static CheatTeleportPollAction DecidePoll(TestCommandScene scene, bool outcomeAdvanced,
            string outcome, bool expired)
        {
            if (outcomeAdvanced && !string.IsNullOrEmpty(outcome))
            {
                if (outcome == CheatTeleportTestMode.OutcomeReplayed)
                    return CheatTeleportPollAction.Ok;
                if (outcome.StartsWith(CheatTeleportTestMode.OutcomeRefusedPrefix, StringComparison.Ordinal))
                    return CheatTeleportPollAction.EntryRefused;
                if (outcome.StartsWith(CheatTeleportTestMode.OutcomeEntryFailedPrefix, StringComparison.Ordinal)
                    || outcome.StartsWith(CheatTeleportTestMode.OutcomeIntentDroppedPrefix, StringComparison.Ordinal))
                    return CheatTeleportPollAction.EntryFailed;
                if (outcome.StartsWith(CheatTeleportTestMode.OutcomeReplayFailedPrefix, StringComparison.Ordinal)
                    || outcome == CheatTeleportTestMode.OutcomeReplayGaveUp)
                    return CheatTeleportPollAction.ReplayFailed;
            }
            if (scene == TestCommandScene.MainMenu)
                return CheatTeleportPollAction.ReturnedToMenu;
            if (expired)
                return CheatTeleportPollAction.Timeout;
            return CheatTeleportPollAction.NotYet;
        }

        /// <summary>The line logged once the intercept opened the dialog.</summary>
        internal static string FormatInterceptedLine(string vesselName, string body, int bodyIndex, double sma,
            bool confirm, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "cheatteleport intercepted: dialog=shown vessel=" + (vesselName ?? string.Empty)
                + " op=" + OrbitOp + " body=" + (body ?? string.Empty)
                + " bodyIndex=" + bodyIndex.ToString(ic)
                + " sma=" + sma.ToString("R", ic)
                + " confirm=" + (confirm ? "1" : "0")
                + " ut=" + ut.ToString("F1", ic);
        }

        /// <summary>The line logged once the dialog's Teleport button was pressed.</summary>
        internal static string FormatPressedLine(string button, int outcomeSeqAtPress)
        {
            return "cheatteleport confirm pressed: button=" + (button ?? string.Empty)
                + " outcomeSeq=" + outcomeSeqAtPress.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The terminal line of the confirmed step.</summary>
        internal static string FormatTerminalLine(bool ok, string outcome, string reason, string vesselName,
            double ut, double elapsed)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return (ok ? "cheatteleport complete: " : "cheatteleport failed: ")
                + (ok ? string.Empty : "reason=" + (reason ?? string.Empty) + " ")
                + "outcome=" + (string.IsNullOrEmpty(outcome) ? "none" : outcome)
                + " vessel=" + (vesselName ?? string.Empty)
                + " ut=" + (double.IsNaN(ut) ? "NaN" : ut.ToString("F1", ic))
                + " elapsed=" + elapsed.ToString("F1", ic) + "s";
        }

        /// <summary>The OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(string body, double sma, bool confirmed,
            string outcome, string vesselName, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", OrbitOp),
                new KeyValuePair<string, string>("body", body ?? string.Empty),
                new KeyValuePair<string, string>("sma", sma.ToString("R", ic)),
                new KeyValuePair<string, string>("dialog", "shown"),
                new KeyValuePair<string, string>("confirmed", confirmed ? "true" : "false"),
            };
            if (confirmed)
            {
                payload.Add(new KeyValuePair<string, string>("outcome", outcome ?? string.Empty));
                payload.Add(new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty));
                payload.Add(new KeyValuePair<string, string>("ut",
                    double.IsNaN(ut) ? "NaN" : ut.ToString("F1", ic)));
            }
            return payload;
        }
    }
}
