using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>The settings the <c>DifficultySettings</c> verb reads and changes.</summary>
    internal struct DifficultySettingsValues
    {
        internal float FundsGain;
        internal float ScienceGain;
        internal float RepGain;
        internal float FundsLoss;
        internal float RepLoss;
        internal bool CrewRespawn;
        internal bool AllowNegative;
        internal string Preset;
        /// <summary><c>on</c> / <c>off</c> / <c>none</c>: the career's allow-negative lock.</summary>
        internal string AllowNegativeLock;
    }

    /// <summary>The change one command asks for; null leaves the setting alone.</summary>
    internal struct DifficultySettingsChange
    {
        internal float? FundsGain;
        internal float? ScienceGain;
        internal float? RepGain;
        internal float? FundsLoss;
        internal float? RepLoss;
        internal bool? CrewRespawn;
        internal bool? AllowNegative;

        internal bool IsEmpty => !FundsGain.HasValue && !ScienceGain.HasValue && !RepGain.HasValue
            && !FundsLoss.HasValue && !RepLoss.HasValue && !CrewRespawn.HasValue && !AllowNegative.HasValue;
    }

    /// <summary>What one completion poll of a <c>DifficultySettings</c> change does.</summary>
    internal enum DifficultySettingsPollAction
    {
        NotYet,
        /// <summary>The dialog is up: move the sliders and press Accept (or, when the switch
        /// asked for is greyed, press Cancel and refuse).</summary>
        ApplyAndAccept,
        DialogNotFound,
        Ok,
        DialogNotClosed,
        Timeout,
    }

    /// <summary>
    /// Pure half of the automation-only <c>DifficultySettings</c> seam verb: a player opens
    /// stock's difficulty settings during a career, moves some sliders and presses Accept; with
    /// no args it only reads the live values.
    ///
    /// <para>Stock order (decompiled KSP 1.12.5): the pause menu's Settings page calls
    /// <c>DifficultyOptionsMenu.Create(mode, CurrentGame.Parameters, false, callback, page)</c>.
    /// The dialog edits that LIVE <c>GameParameters</c> object, keeps a copy for Cancel, marks
    /// the preset Custom and spawns the <c>GameDifficulty</c> popup. Accept and Cancel both run
    /// <c>Dismiss</c>: the callback (whose body is <c>CurrentGame.Parameters = pars</c>, the
    /// edited object on Accept, the copy on Cancel), <c>GameEvents.OnDifficultySettingsDismiss</c>,
    /// the control lock removed, the menu destroyed. The menu takes its control lock in
    /// <c>Start</c>, one frame after Create, so the seam leaves it up for a few frames. Each
    /// multiplier slider runs 10% to 1000% in 10% steps.</para>
    ///
    /// <para>The "Allow negative funds / science" switch is asked the way the dialog asks it,
    /// <c>AdvancedParams.Interactible(member, pars)</c>, which Parsek answers false for a
    /// career that has its lock; the switch the player could not click is not clicked.</para>
    ///
    /// <para>Grammar: <c>cmd=DifficultySettings [fundsGain=] [scienceGain=] [repGain=]
    /// [fundsLoss=] [repLoss=]</c> (0.1 to 10 in 0.1 steps) <c>[crewRespawn=true|false]
    /// [allowNegative=true|false]</c>, FLIGHT or the Space Center, a career. Reading is
    /// single-phase, a change TWO-PHASE; RequiresGameLoaded, default budget.</para>
    /// </summary>
    internal static class TestCommandDifficultySettings
    {
        internal const string Verb = "DifficultySettings";
        internal const string FundsGainKey = "fundsGain";
        internal const string ScienceGainKey = "scienceGain";
        internal const string RepGainKey = "repGain";
        internal const string FundsLossKey = "fundsLoss";
        internal const string RepLossKey = "repLoss";
        internal const string CrewRespawnKey = "crewRespawn";
        internal const string AllowNegativeKey = "allowNegative";

        internal const string MultiplierArgInvalidReason = "difficultysettings-multiplier-arg-invalid";
        internal const string SwitchArgInvalidReason = "difficultysettings-switch-arg-invalid";
        internal const string WrongSceneReason = "difficultysettings-wrong-scene";
        internal const string NotCareerReason = "difficultysettings-not-career";
        internal const string DialogAlreadyOpenReason = "difficultysettings-dialog-already-open";
        // Decided with the dialog up: Cancel is pressed and nothing changed.
        internal const string AllowNegativeLockedReason = "difficultysettings-allow-negative-locked";

        internal const string DialogNotFoundReason = "difficultysettings-dialog-not-found";
        internal const string ButtonNotFoundReason = "difficultysettings-button-not-found";
        internal const string NotAppliedReason = "difficultysettings-not-applied";
        internal const string DialogNotClosedReason = "difficultysettings-dialog-not-closed";
        internal const string TimeoutReason = "difficultysettings-timeout";

        /// <summary>The REJECTED vocabulary, in gate order. hlib.DIFFICULTYSETTINGS_REASONS
        /// mirrors it (DifficultySettingsSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "difficultysettings-multiplier-arg-invalid",
            "difficultysettings-switch-arg-invalid",
            "difficultysettings-wrong-scene",
            "difficultysettings-not-career",
            "difficultysettings-dialog-already-open",
            "difficultysettings-allow-negative-locked",
        };

        /// <summary>The ERROR vocabulary. hlib.DIFFICULTYSETTINGS_ERROR_REASONS mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "difficultysettings-dialog-not-found",
            "difficultysettings-button-not-found",
            "difficultysettings-not-applied",
            "difficultysettings-dialog-not-closed",
            "difficultysettings-timeout",
        };

        /// <summary>The stock dialog's <c>MultiOptionDialog</c> name.</summary>
        internal const string DialogName = "GameDifficulty";

        /// <summary>The label tags of the dialog's two bottom buttons (their callbacks are
        /// closures with no stable name, and the preset toggles share the button type).</summary>
        internal const string AcceptLabelTag = "#autoLOC_190328";
        internal const string CancelLabelTag = "#autoLOC_190323";

        /// <summary>The control lock the menu takes in its <c>Start</c> and drops in
        /// <c>Dismiss</c>.</summary>
        internal const string ControlLockId = "difficultyOptionsMenu";

        internal const float MinMultiplier = 0.1f;
        internal const float MaxMultiplier = 10f;

        /// <summary>Frames the dialog stays up before the seam presses a button, so the menu's
        /// <c>Start</c> (which takes the control lock) is behind it.</summary>
        internal const int OpenSettleFrames = 5;

        /// <summary>Frames within which the dialog must appear, and must be gone again.</summary>
        internal const int DialogWaitFrames = 60;

        /// <summary>Frames after the press before the OK.</summary>
        internal const int CloseSettleFrames = 2;

        /// <summary>Parses the args; null on success or the refusal reason.
        /// <paramref name="badKey"/> names the arg at fault.</summary>
        internal static string ParseChange(
            Func<string, string> arg, out DifficultySettingsChange change, out string badKey)
        {
            change = default(DifficultySettingsChange);
            badKey = null;
            if (!TryMultiplier(arg(FundsGainKey), out change.FundsGain)) badKey = FundsGainKey;
            else if (!TryMultiplier(arg(ScienceGainKey), out change.ScienceGain)) badKey = ScienceGainKey;
            else if (!TryMultiplier(arg(RepGainKey), out change.RepGain)) badKey = RepGainKey;
            else if (!TryMultiplier(arg(FundsLossKey), out change.FundsLoss)) badKey = FundsLossKey;
            else if (!TryMultiplier(arg(RepLossKey), out change.RepLoss)) badKey = RepLossKey;
            if (badKey != null) return MultiplierArgInvalidReason;
            if (!TrySwitch(arg(CrewRespawnKey), out change.CrewRespawn)) badKey = CrewRespawnKey;
            else if (!TrySwitch(arg(AllowNegativeKey), out change.AllowNegative)) badKey = AllowNegativeKey;
            return badKey != null ? SwitchArgInvalidReason : null;
        }

        // A slider position: whole tenths from 0.1 to 10, stored as stock stores it,
        // Round(v) / 10 in float.
        private static bool TryMultiplier(string raw, out float? value)
        {
            value = null;
            if (string.IsNullOrEmpty(raw)) return true;
            if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double parsed))
                return false;
            double tenths = Math.Round(parsed * 10.0);
            if (Math.Abs(parsed * 10.0 - tenths) > 1e-6 || tenths < 1.0 || tenths > 100.0) return false;
            value = (float)tenths / 10f;
            return true;
        }

        private static bool TrySwitch(string raw, out bool? value)
        {
            value = null;
            if (string.IsNullOrEmpty(raw)) return true;
            if (raw != "true" && raw != "false") return false;
            value = raw == "true";
            return true;
        }

        /// <summary>The gate decided at dispatch, before the dialog opens. Null to proceed.</summary>
        internal static string DecideGate(
            TestCommandScene scene, bool isCareer, bool isChange, bool dialogAlreadyOpen)
        {
            if (scene != TestCommandScene.SpaceCenter && scene != TestCommandScene.Flight)
                return WrongSceneReason;
            if (!isCareer) return NotCareerReason;
            if (isChange && dialogAlreadyOpen) return DialogAlreadyOpenReason;
            return null;
        }

        /// <summary>One completion poll of a change.</summary>
        internal static DifficultySettingsPollAction DecidePoll(
            bool pressed, bool dialogFound, bool controlLockHeld, int framesInPhase, bool expired)
        {
            if (expired) return DifficultySettingsPollAction.Timeout;
            if (!pressed)
            {
                if (framesInPhase < OpenSettleFrames) return DifficultySettingsPollAction.NotYet;
                if (dialogFound) return DifficultySettingsPollAction.ApplyAndAccept;
                return framesInPhase >= DialogWaitFrames
                    ? DifficultySettingsPollAction.DialogNotFound
                    : DifficultySettingsPollAction.NotYet;
            }
            if (dialogFound || controlLockHeld)
                return framesInPhase >= DialogWaitFrames
                    ? DifficultySettingsPollAction.DialogNotClosed
                    : DifficultySettingsPollAction.NotYet;
            return framesInPhase >= CloseSettleFrames
                ? DifficultySettingsPollAction.Ok
                : DifficultySettingsPollAction.NotYet;
        }

        /// <summary>The values after <paramref name="change"/>; an unset field keeps
        /// <paramref name="before"/>'s.</summary>
        internal static DifficultySettingsValues Expected(
            DifficultySettingsValues before, DifficultySettingsChange change)
        {
            before.FundsGain = change.FundsGain ?? before.FundsGain;
            before.ScienceGain = change.ScienceGain ?? before.ScienceGain;
            before.RepGain = change.RepGain ?? before.RepGain;
            before.FundsLoss = change.FundsLoss ?? before.FundsLoss;
            before.RepLoss = change.RepLoss ?? before.RepLoss;
            before.CrewRespawn = change.CrewRespawn ?? before.CrewRespawn;
            before.AllowNegative = change.AllowNegative ?? before.AllowNegative;
            return before;
        }

        /// <summary>Whether the seven settings agree (the preset and the lock are not compared:
        /// stock marks the preset Custom by itself).</summary>
        internal static bool SameSettings(DifficultySettingsValues a, DifficultySettingsValues b)
            => a.FundsGain == b.FundsGain && a.ScienceGain == b.ScienceGain && a.RepGain == b.RepGain
                && a.FundsLoss == b.FundsLoss && a.RepLoss == b.RepLoss
                && a.CrewRespawn == b.CrewRespawn && a.AllowNegative == b.AllowNegative;

        /// <summary>The payload of a read and of an accepted change, in the log line's order.</summary>
        internal static List<KeyValuePair<string, string>> BuildPayload(string op, DifficultySettingsValues v)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", op),
                new KeyValuePair<string, string>(FundsGainKey, F(v.FundsGain)),
                new KeyValuePair<string, string>(ScienceGainKey, F(v.ScienceGain)),
                new KeyValuePair<string, string>(RepGainKey, F(v.RepGain)),
                new KeyValuePair<string, string>(FundsLossKey, F(v.FundsLoss)),
                new KeyValuePair<string, string>(RepLossKey, F(v.RepLoss)),
                new KeyValuePair<string, string>(CrewRespawnKey, v.CrewRespawn ? "true" : "false"),
                new KeyValuePair<string, string>(AllowNegativeKey, v.AllowNegative ? "true" : "false"),
                new KeyValuePair<string, string>("allowNegativeLock", v.AllowNegativeLock ?? "none"),
                new KeyValuePair<string, string>("preset", v.Preset ?? string.Empty),
            };
        }

        /// <summary>The grep-stable line: <c>difficultysettings op=read|set fundsGain=1.0 ...</c>
        /// (the live values, read back after an Accept).</summary>
        internal static string FormatLine(string op, DifficultySettingsValues v)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, string> kv in BuildPayload(op, v))
                parts.Add(kv.Key + "=" + kv.Value);
            return "difficultysettings " + string.Join(" ", parts.ToArray());
        }

        private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);
    }
}
