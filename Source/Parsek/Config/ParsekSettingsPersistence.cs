using System;
using System.Globalization;
using System.IO;
using System.Security;
namespace Parsek
{
    /// <summary>
    /// Persists user-modified Parsek settings to an external config file at
    /// <c>GameData/Parsek/settings.cfg</c>, surviving rewind, save/load, and
    /// KSP session restarts.
    ///
    /// <para>
    /// Motivation: <see cref="ParsekSettings"/> inherits from
    /// <c>GameParameters.CustomParameterNode</c>, so values live inside
    /// <c>HighLogic.CurrentGame.Parameters</c> and are reset every time KSP
    /// loads a save (including the parsek_rw_* rewind quicksaves). The user
    /// expectation is that settings they explicitly changed should stick —
    /// they represent user intent, not per-save state.
    /// </para>
    ///
    /// <para>
    /// This store holds the authoritative value for a small set of
    /// user-intent settings. After KSP loads GameParameters, callers invoke
    /// <see cref="ApplyTo"/> to overwrite the loaded (stale) values with
    /// the persisted (fresh) ones. Callers that mutate settings via the UI
    /// invoke <see cref="MarkDirty"/> so the change is flushed to disk.
    /// </para>
    ///
    /// <para>
    /// Tracks user-intent settings that must survive rewind, quickload,
    /// KSP's save/scene GameParameters reloads, and session restart. Add
    /// more fields here if additional settings need the same survival
    /// semantics.
    /// </para>
    /// </summary>
    internal static class ParsekSettingsPersistence
    {
        private const string Tag = "SettingsStore";
        private const string FileName = "settings.cfg";
        private const string RootNodeName = "PARSEK_SETTINGS";
        private const string GhostCameraCutoffKey = "ghostCameraCutoffKm";
        private const string ReadableSidecarMirrorsKey = "writeReadableSidecarMirrors";
        // showCommittedFutureOverlays / blockCommittedActions / autoBackupExistingSaves
        // keys were retired in the 2026-08-27 settings simplification (the behaviors are
        // permanently on) and showRouteLines with the supply route overview line; stale
        // keys in an existing settings.cfg are simply not read and drop out on the next
        // Save().
        private const string GhostRenderTracingKey = "ghostRenderTracing";
        private const string MapRenderTracingKey = "mapRenderTracing";
        private const string LedgerTracingKey = "ledgerTracing";
        private const string RenderProbeKey = "renderProbe";
        // Install-wide since 2026-09-26: before, these three lived only in the per-save
        // GameParameters node, so an F9 or a rewind reverted them and a new save started
        // from the field initializers.
        private const string VerboseLoggingKey = "verboseLogging";
        private const string SamplingDensityKey = "samplingDensity";
        private const string GhostAudioVolumeKey = "ghostAudioVolume";
        private const string UiComplexityModeKey = "uiComplexityMode";
        private const string WarpYearKey = "warpYear";
        private const string WarpDayKey = "warpDay";
        private const string WarpHourKey = "warpHour";
        private const string WarpMinuteKey = "warpMinute";
        // The Watching box's top-left corner in scaled-root UI units (WatchOverlayBox).
        private const string WatchOverlayXKey = "watchOverlayX";
        private const string WatchOverlayYKey = "watchOverlayY";
        // The key that opens and closes the Parsek menus (ParsekKeyBindings), bound in the
        // stock Settings > Input screen. Stored as the stock KeyCodeExtended text of each side.
        private const string ToggleMenusKeyPrimaryKey = "toggleMenusKeyPrimary";
        private const string ToggleMenusKeySecondaryKey = "toggleMenusKeySecondary";

        // Null = no stored value (use defaults / whatever GameParameters loaded).
        // Non-null = user-set override, applied over GameParameters on load.
        private static bool? storedReadableSidecarMirrors;
        private static bool? storedGhostRenderTracing;
        private static bool? storedMapRenderTracing;
        private static bool? storedLedgerTracing;
        private static bool? storedRenderProbe;
        private static bool? storedVerboseLogging;
        // Raw preset int (0=Low, 1=Medium, 2=High); an out-of-range value never reaches
        // this field (the loader and RecordSamplingDensity both drop it).
        private static int? storedSamplingDensity;
        // Clamped to [0, 1] on the way in, like the Settings slider.
        private static float? storedGhostAudioVolume;
        // Test-only redirect of the file location, so xUnit can round-trip the store
        // through a real file (KSPUtil.ApplicationRootPath is unavailable headless).
        private static string filePathOverrideForTesting;
        // Basic / Advanced UI complexity mode (design 6.2). Persisted as an int
        // (0=Basic, 1=Advanced); null = never resolved on this install, which is the
        // ONLY state that lets the first-run footprint resolution of design 7.3 run.
        private static int? storedUiComplexityMode;
        // Warp-to-time draft inputs (Timeline window). Pure UI state persisted across
        // sessions so the user need not re-type a frequently-used target date.
        private static int? storedWarpYear;
        private static int? storedWarpDay;
        private static int? storedWarpHour;
        private static int? storedWarpMinute;
        // The Watching box position the player dragged it to, in scaled-root UI units;
        // both null = the default spot. Set and cleared together, never one alone.
        private static float? storedWatchOverlayX;
        private static float? storedWatchOverlayY;
        // The Parsek menus key, each side as stock KeyCodeExtended text ("Y", "None");
        // both null = never bound by the player (the default key). Set together.
        private static string storedToggleMenusKeyPrimary;
        private static string storedToggleMenusKeySecondary;
        private static bool loaded;

        /// <summary>
        /// Resolves the settings file path under GameData/Parsek/PluginData/.
        /// PluginData is the KSP convention for runtime-written, non-asset state:
        /// it's excluded from ModuleManager's patch cache, survives mod updates
        /// (as long as the user doesn't wipe the folder), and is the standard
        /// place mods store per-installation settings.
        /// </summary>
        internal static string GetFilePath()
        {
            if (!string.IsNullOrEmpty(filePathOverrideForTesting))
                return filePathOverrideForTesting;
            string root = KSPUtil.ApplicationRootPath ?? "";
            return Path.Combine(root, "GameData", "Parsek", "PluginData", FileName);
        }

        /// <summary>
        /// Loads the settings file from disk into the static store. Safe to call
        /// multiple times — subsequent calls are no-ops unless <see cref="ResetForTesting"/>
        /// was called. Missing file is not an error (first-run case).
        /// </summary>
        internal static void LoadIfNeeded()
        {
            if (loaded) return;
            loaded = true;

            string path = GetFilePath();
            FileIOUtils.SweepStaleSafeWriteTemp(path, Tag);
            if (!File.Exists(path))
            {
                ParsekLog.Verbose(Tag, $"No settings file at '{path}' — using defaults");
                return;
            }

            try
            {
                ConfigNode root = ConfigNode.Load(path);
                if (root == null)
                {
                    ParsekLog.Warn(Tag, $"ConfigNode.Load returned null for '{path}' — using defaults");
                    return;
                }

                // ConfigNode.Load returns the node containing the file contents directly,
                // which for our format is the PARSEK_SETTINGS body. Values live at the top level.
                string cutoffStr = root.GetValue(GhostCameraCutoffKey);
                if (!string.IsNullOrEmpty(cutoffStr))
                {
                    ParsekLog.Verbose(Tag,
                        $"Settings file '{path}' contains deprecated {GhostCameraCutoffKey}=" +
                        $"'{cutoffStr}' — ignoring; watch cutoff is fixed at " +
                        $"{DistanceThresholds.GhostFlight.DefaultWatchCameraCutoffKm.ToString("F0", CultureInfo.InvariantCulture)}km");
                }

                TryLoadBool(root, path, ReadableSidecarMirrorsKey, ref storedReadableSidecarMirrors);
                TryLoadBool(root, path, GhostRenderTracingKey, ref storedGhostRenderTracing);
                TryLoadBool(root, path, MapRenderTracingKey, ref storedMapRenderTracing);
                TryLoadBool(root, path, LedgerTracingKey, ref storedLedgerTracing);
                TryLoadBool(root, path, RenderProbeKey, ref storedRenderProbe);
                TryLoadBool(root, path, VerboseLoggingKey, ref storedVerboseLogging);
                storedSamplingDensity = ParseStoredSamplingDensity(root, path);
                storedGhostAudioVolume = ParseStoredGhostAudioVolume(root, path);

                storedUiComplexityMode = ParseStoredInt(root, UiComplexityModeKey);

                storedWarpYear = ParseStoredInt(root, WarpYearKey);
                storedWarpDay = ParseStoredInt(root, WarpDayKey);
                storedWarpHour = ParseStoredInt(root, WarpHourKey);
                storedWarpMinute = ParseStoredInt(root, WarpMinuteKey);
                LoadWatchOverlayPosition(root, path);
                LoadToggleMenusKey(root);

                ParsekLog.Info(Tag,
                    $"Loaded settings from '{path}': writeReadableSidecarMirrors=" +
                    (storedReadableSidecarMirrors.HasValue ? storedReadableSidecarMirrors.Value.ToString() : "<default>") +
                    $" ghostRenderTracing={(storedGhostRenderTracing.HasValue ? storedGhostRenderTracing.Value.ToString() : "<default>")}" +
                    $" mapRenderTracing={(storedMapRenderTracing.HasValue ? storedMapRenderTracing.Value.ToString() : "<default>")}" +
                    $" ledgerTracing={(storedLedgerTracing.HasValue ? storedLedgerTracing.Value.ToString() : "<default>")}" +
                    $" renderProbe={(storedRenderProbe.HasValue ? storedRenderProbe.Value.ToString() : "<default>")}" +
                    $" verboseLogging={(storedVerboseLogging.HasValue ? storedVerboseLogging.Value.ToString() : "<default>")}" +
                    $" samplingDensity={(storedSamplingDensity.HasValue ? storedSamplingDensity.Value.ToString(CultureInfo.InvariantCulture) : "<default>")}" +
                    $" ghostAudioVolume={(storedGhostAudioVolume.HasValue ? storedGhostAudioVolume.Value.ToString("R", CultureInfo.InvariantCulture) : "<default>")}" +
                    $" uiComplexityMode={(storedUiComplexityMode.HasValue ? storedUiComplexityMode.Value.ToString(CultureInfo.InvariantCulture) : "<default>")}" +
                    $" watchOverlay={FormatWatchOverlayPosition("<default>")}" +
                    $" toggleMenusKey={FormatToggleMenusKey("<default>")}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Failed to load settings file '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// Reads <paramref name="key"/> from <paramref name="root"/> as a bool override:
        /// stores it when present and parseable, otherwise verbose-logs the using-default
        /// case. Folds the six byte-identical per-key read blocks in <see cref="LoadIfNeeded"/>.
        /// </summary>
        private static void TryLoadBool(ConfigNode root, string path, string key, ref bool? stored)
        {
            string raw = root.GetValue(key);
            if (!string.IsNullOrEmpty(raw)
                && bool.TryParse(raw, out bool parsed))
            {
                stored = parsed;
            }
            else
            {
                ParsekLog.Verbose(Tag, $"Settings file '{path}' has no {key} — using default");
            }
        }

        /// <summary>
        /// The stored sample-density preset, or null when the key is absent or holds
        /// anything but 0, 1 or 2 (a bad value is warned and ignored, so the save's own
        /// preset keeps governing rather than a guess).
        /// </summary>
        internal static int? ParseStoredSamplingDensity(ConfigNode root, string path)
        {
            string raw = root.GetValue(SamplingDensityKey);
            if (string.IsNullOrEmpty(raw))
            {
                ParsekLog.Verbose(Tag, $"Settings file '{path}' has no {SamplingDensityKey} - using default");
                return null;
            }
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                && IsValidSamplingDensity(v))
                return v;
            ParsekLog.Warn(Tag,
                $"Settings file '{path}' has invalid {SamplingDensityKey}='{raw}' - ignoring (expected 0, 1 or 2)");
            return null;
        }

        /// <summary>
        /// The stored ghost audio volume clamped to [0, 1], or null when the key is absent
        /// or not a finite number (warned and ignored).
        /// </summary>
        internal static float? ParseStoredGhostAudioVolume(ConfigNode root, string path)
        {
            string raw = root.GetValue(GhostAudioVolumeKey);
            if (string.IsNullOrEmpty(raw))
            {
                ParsekLog.Verbose(Tag, $"Settings file '{path}' has no {GhostAudioVolumeKey} - using default");
                return null;
            }
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                && !float.IsNaN(v) && !float.IsInfinity(v))
                return ClampGhostAudioVolume(v);
            ParsekLog.Warn(Tag,
                $"Settings file '{path}' has invalid {GhostAudioVolumeKey}='{raw}' - ignoring");
            return null;
        }

        internal static bool IsValidSamplingDensity(int value) => value >= 0 && value <= 2;

        internal static float ClampGhostAudioVolume(float value)
            => value < 0f ? 0f : value > 1f ? 1f : value;

        private static int? ParseStoredInt(ConfigNode root, string key)
        {
            string raw = root.GetValue(key);
            if (!string.IsNullOrEmpty(raw)
                && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return v;
            return null;
        }

        /// <summary>
        /// Records the Timeline warp-to-time draft inputs and writes them to disk. Called
        /// when the Timeline window closes. Guards against the xUnit / non-Unity context
        /// where KSPUtil.ApplicationRootPath throws (the in-memory store is still updated).
        /// </summary>
        internal static void RecordWarpDate(int year, int day, int hour, int minute)
        {
            try { LoadIfNeeded(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"RecordWarpDate: LoadIfNeeded threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — using in-memory fallback");
            }
            storedWarpYear = year;
            storedWarpDay = day;
            storedWarpHour = hour;
            storedWarpMinute = minute;
            try { Save(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"RecordWarpDate: Save threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — store is in-memory only");
            }
        }

        /// <summary>
        /// Parses a stored Watching box position: both coordinates must be present, parse
        /// invariantly and be finite, and neither may be absurdly far off any screen;
        /// otherwise there is no stored position and the box sits at its default spot.
        /// Negative or past-the-edge values inside the bound are kept: the draw clamps the
        /// whole box onto whatever screen it meets (WatchOverlayBox), and keeping the raw
        /// value lets the box return to it when a larger screen comes back.
        /// </summary>
        internal static bool TryParseWatchOverlayPosition(string rawX, string rawY,
            out float x, out float y)
        {
            x = 0f;
            y = 0f;
            if (string.IsNullOrEmpty(rawX) || string.IsNullOrEmpty(rawY)) return false;
            if (!float.TryParse(rawX, NumberStyles.Float, CultureInfo.InvariantCulture, out float px)
                || !float.TryParse(rawY, NumberStyles.Float, CultureInfo.InvariantCulture, out float py))
                return false;
            if (!IsUsableWatchOverlayCoordinate(px) || !IsUsableWatchOverlayCoordinate(py))
                return false;
            x = px;
            y = py;
            return true;
        }

        /// <summary>Bound on a stored coordinate, in scaled-root units: far beyond any real
        /// screen, so only a corrupt or hand-mangled value is refused.</summary>
        internal const float WatchOverlayCoordinateLimit = 100000f;

        internal static bool IsUsableWatchOverlayCoordinate(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v)
                && v > -WatchOverlayCoordinateLimit && v < WatchOverlayCoordinateLimit;
        }

        private static void LoadWatchOverlayPosition(ConfigNode root, string path)
        {
            string rawX = root.GetValue(WatchOverlayXKey);
            string rawY = root.GetValue(WatchOverlayYKey);
            if (TryParseWatchOverlayPosition(rawX, rawY, out float x, out float y))
            {
                storedWatchOverlayX = x;
                storedWatchOverlayY = y;
                return;
            }
            storedWatchOverlayX = null;
            storedWatchOverlayY = null;
            if (!string.IsNullOrEmpty(rawX) || !string.IsNullOrEmpty(rawY))
                ParsekLog.Verbose(Tag,
                    $"Settings file '{path}' has an unusable Watching box position " +
                    $"{WatchOverlayXKey}='{rawX ?? ""}' {WatchOverlayYKey}='{rawY ?? ""}' - default spot used");
        }

        private static string FormatWatchOverlayPosition(string absent)
        {
            if (!storedWatchOverlayX.HasValue || !storedWatchOverlayY.HasValue) return absent;
            return "(" + storedWatchOverlayX.Value.ToString("R", CultureInfo.InvariantCulture)
                + "," + storedWatchOverlayY.Value.ToString("R", CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>
        /// The Watching box position the player saved, in scaled-root UI units; false when
        /// none is stored (the default spot applies).
        /// </summary>
        internal static bool TryGetStoredWatchOverlayPosition(out float x, out float y)
        {
            LoadGuarded("TryGetStoredWatchOverlayPosition");
            x = storedWatchOverlayX ?? 0f;
            y = storedWatchOverlayY ?? 0f;
            return storedWatchOverlayX.HasValue && storedWatchOverlayY.HasValue;
        }

        /// <summary>
        /// Stores the Watching box position at the end of a drag and writes the file. Called
        /// once per drag end, never per frame. A non-finite or out-of-bound value is refused.
        /// </summary>
        internal static void RecordWatchOverlayPosition(float x, float y)
        {
            LoadGuarded("RecordWatchOverlayPosition");
            if (!IsUsableWatchOverlayCoordinate(x) || !IsUsableWatchOverlayCoordinate(y))
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "RecordWatchOverlayPosition: refusing unusable position ({0},{1})", x, y));
                return;
            }
            if (storedWatchOverlayX == x && storedWatchOverlayY == y) return;
            storedWatchOverlayX = x;
            storedWatchOverlayY = y;
            SaveGuarded("RecordWatchOverlayPosition");
        }

        /// <summary>Forgets the saved Watching box position (the double-click reset) and
        /// writes the file when one was stored.</summary>
        internal static void ClearWatchOverlayPosition()
        {
            LoadGuarded("ClearWatchOverlayPosition");
            if (!storedWatchOverlayX.HasValue && !storedWatchOverlayY.HasValue) return;
            storedWatchOverlayX = null;
            storedWatchOverlayY = null;
            SaveGuarded("ClearWatchOverlayPosition");
        }

        private static void LoadToggleMenusKey(ConfigNode root)
        {
            string primary = root.GetValue(ToggleMenusKeyPrimaryKey);
            string secondary = root.GetValue(ToggleMenusKeySecondaryKey);
            if (primary == null && secondary == null)
                return;
            // A half-written pair keeps the side it has and reads the other as unbound.
            storedToggleMenusKeyPrimary = NormalizeKeyText(primary);
            storedToggleMenusKeySecondary = NormalizeKeyText(secondary);
        }

        /// <summary>Pure: an empty or missing side of a key reads as stock's "None".</summary>
        internal static string NormalizeKeyText(string raw)
            => string.IsNullOrEmpty(raw) ? "None" : raw.Trim();

        private static string FormatToggleMenusKey(string unset)
            => storedToggleMenusKeyPrimary == null
                ? unset
                : storedToggleMenusKeyPrimary + "/" + storedToggleMenusKeySecondary;

        /// <summary>
        /// The stored Parsek menus key, each side as stock KeyCodeExtended text; false when
        /// the player never bound it (use the default key).
        /// </summary>
        internal static bool TryGetStoredToggleMenusKey(out string primary, out string secondary)
        {
            LoadGuarded("TryGetStoredToggleMenusKey");
            primary = storedToggleMenusKeyPrimary;
            secondary = storedToggleMenusKeySecondary;
            return primary != null && secondary != null;
        }

        /// <summary>
        /// Stores the Parsek menus key and writes the file when it changed. Called when stock
        /// saves its own settings (the Settings screen's Apply / Accept, Reset), never per frame.
        /// </summary>
        internal static void RecordToggleMenusKey(string primary, string secondary)
        {
            LoadGuarded("RecordToggleMenusKey");
            primary = NormalizeKeyText(primary);
            secondary = NormalizeKeyText(secondary);
            if (primary == storedToggleMenusKeyPrimary && secondary == storedToggleMenusKeySecondary)
                return;
            storedToggleMenusKeyPrimary = primary;
            storedToggleMenusKeySecondary = secondary;
            SaveGuarded("RecordToggleMenusKey");
        }

        private static void LoadGuarded(string name)
        {
            try { LoadIfNeeded(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"{name}: LoadIfNeeded threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) - using in-memory fallback");
            }
        }

        private static void SaveGuarded(string name)
        {
            try { Save(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"{name}: Save threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) - store is in-memory only");
            }
        }

        /// <summary>
        /// Applies any stored user-override values on top of the current
        /// <see cref="ParsekSettings"/> instance. Called from
        /// <c>ParsekScenario.OnLoad</c> after KSP's GameParameters restore runs.
        /// </summary>
        /// <param name="scenarioNodePopulated">
        /// Footprint signal 2 of design 7.3: true when the save's
        /// <c>SCENARIO{name=ParsekScenario}</c> node carries real Parsek data (not the
        /// empty name+scene node KSP injects on first AddToAllGames contact). Passed as
        /// a BARE BOOL by <c>ParsekScenario.OnLoad</c>, which is the only caller with
        /// the node in hand: the whole mode vocabulary stays inside the UI / settings
        /// layer so the phase-8 grep gate can keep `ParsekScenario.cs` un-allowlisted.
        /// Defaults to false so unit tests and any future caller without a node opt out
        /// of this signal rather than fabricating one.
        /// </param>
        internal static void ApplyTo(ParsekSettings settings, bool scenarioNodePopulated = false)
        {
            if (settings == null) return;
            LoadIfNeeded();

            if (storedReadableSidecarMirrors.HasValue
                && storedReadableSidecarMirrors.Value != settings.writeReadableSidecarMirrors)
            {
                bool prev = settings.writeReadableSidecarMirrors;
                settings.writeReadableSidecarMirrors = storedReadableSidecarMirrors.Value;
                ParsekLog.Info(Tag,
                    $"Restored writeReadableSidecarMirrors {prev} -> {storedReadableSidecarMirrors.Value} from persistent store");
            }

            if (storedGhostRenderTracing.HasValue
                && storedGhostRenderTracing.Value != settings.ghostRenderTracing)
            {
                bool prev = settings.ghostRenderTracing;
                settings.ghostRenderTracing = storedGhostRenderTracing.Value;
                ParsekLog.Info(Tag,
                    $"Restored ghostRenderTracing {prev} -> {storedGhostRenderTracing.Value} from persistent store");
            }

            if (storedMapRenderTracing.HasValue
                && storedMapRenderTracing.Value != settings.mapRenderTracing)
            {
                bool prev = settings.mapRenderTracing;
                settings.mapRenderTracing = storedMapRenderTracing.Value;
                ParsekLog.Info(Tag,
                    $"Restored mapRenderTracing {prev} -> {storedMapRenderTracing.Value} from persistent store");
            }

            if (storedLedgerTracing.HasValue
                && storedLedgerTracing.Value != settings.ledgerTracing)
            {
                bool prev = settings.ledgerTracing;
                settings.ledgerTracing = storedLedgerTracing.Value;
                ParsekLog.Info(Tag,
                    $"Restored ledgerTracing {prev} -> {storedLedgerTracing.Value} from persistent store");
            }

            if (storedRenderProbe.HasValue
                && storedRenderProbe.Value != settings.renderProbe)
            {
                bool prev = settings.renderProbe;
                settings.renderProbe = storedRenderProbe.Value;
                ParsekLog.Info(Tag,
                    $"Restored renderProbe {prev} -> {storedRenderProbe.Value} from persistent store");
            }

            if (storedVerboseLogging.HasValue
                && storedVerboseLogging.Value != settings.verboseLogging)
            {
                bool prev = settings.verboseLogging;
                settings.verboseLogging = storedVerboseLogging.Value;
                ParsekLog.Info(Tag,
                    $"Restored verboseLogging {prev} -> {storedVerboseLogging.Value} from persistent store");
            }

            if (storedSamplingDensity.HasValue
                && storedSamplingDensity.Value != settings.samplingDensity)
            {
                int prev = settings.samplingDensity;
                settings.samplingDensity = storedSamplingDensity.Value;
                ParsekLog.Info(Tag,
                    $"Restored samplingDensity {prev.ToString(CultureInfo.InvariantCulture)} -> " +
                    $"{storedSamplingDensity.Value.ToString(CultureInfo.InvariantCulture)} from persistent store");
            }

            if (storedGhostAudioVolume.HasValue
                && storedGhostAudioVolume.Value != settings.ghostAudioVolume)
            {
                float prev = settings.ghostAudioVolume;
                settings.ghostAudioVolume = storedGhostAudioVolume.Value;
                ParsekLog.Info(Tag,
                    $"Restored ghostAudioVolume {prev.ToString("R", CultureInfo.InvariantCulture)} -> " +
                    $"{storedGhostAudioVolume.Value.ToString("R", CultureInfo.InvariantCulture)} from persistent store");
            }

            ApplyUiComplexityMode(settings, scenarioNodePopulated);
        }

        /// <summary>
        /// Restores the persisted UI complexity mode, or resolves it once per install
        /// when no key is stored yet (design 7.3).
        ///
        /// <para>Ordering is the whole point: the STORED branch is checked first and
        /// returns, so an absent key is the only path that can ever reach footprint
        /// resolution. Both branches converge on
        /// <see cref="UiSurfaceVisibility.ResolveMode"/>, which takes the stored value as
        /// an input, so the stored-wins precedence cannot be inverted anywhere else.</para>
        ///
        /// <para>Resolution PERSISTS immediately. Without that, resolution would re-run
        /// each session, and by session 2 even a brand-new install has a footprint (its
        /// own `Parsek/` sidecar dir and populated scenario node), silently flipping a
        /// new player from Basic to Advanced. Persist-on-resolve makes this run at most
        /// once per install, ever, and makes "stored value present" the steady state -
        /// which is also why no cold-load gate is needed here.</para>
        /// </summary>
        private static void ApplyUiComplexityMode(ParsekSettings settings, bool scenarioNodePopulated)
        {
            if (storedUiComplexityMode.HasValue)
            {
                if (storedUiComplexityMode.Value != settings.uiComplexityMode)
                {
                    int prev = settings.uiComplexityMode;
                    settings.uiComplexityMode = storedUiComplexityMode.Value;
                    ParsekLog.Info(Tag,
                        $"Restored uiComplexityMode {prev} -> {storedUiComplexityMode.Value} from persistent store");
                }
                return;
            }

            // Signal 3 must be read BEFORE the persist below, or the key this very call
            // writes would make the store look pre-populated on its own resolution.
            bool storedSettingsKeys = HasAnyStoredValue();
            bool savesParsekDir = SavesRootHasParsekDirectory(SafeSavesRootPath());
            bool footprint = savesParsekDir || scenarioNodePopulated || storedSettingsKeys;

            UiComplexityMode resolved = UiSurfaceVisibility.ResolveMode(null, footprint);
            settings.UiComplexityModeLevel = resolved;
            RecordUiComplexityMode((int)resolved);

            // Tagged [UI] rather than [SettingsStore]: design 12.1 gives the [UI] tag
            // ownership of mode events, and this is the mode's birth line.
            ParsekLog.Info("UI",
                $"First-run default resolved: uiComplexityMode={resolved} " +
                $"installHasParsekFootprint={footprint} " +
                $"(savesParsekDir={savesParsekDir} scenarioNodePopulated={scenarioNodePopulated} " +
                $"storedSettingsKeys={storedSettingsKeys}) persisted=true");
        }

        /// <summary>
        /// Footprint signal 1 of design 7.3: true when ANY save folder directly under
        /// <paramref name="savesRootPath"/> carries a <c>Parsek/</c> subdirectory. Cheap
        /// <see cref="Directory.Exists"/> walk, no <c>.sfs</c> parsing.
        ///
        /// <para>Takes the saves root as a PARAMETER (rather than reading
        /// <c>KSPUtil.ApplicationRootPath</c> itself) so xUnit can drive it with a temp
        /// directory; <see cref="SafeSavesRootPath"/> supplies the live value.</para>
        ///
        /// <para>An unreadable root returns false (no footprint). That biases toward
        /// Basic, but only when signals 2 and 3 are ALSO absent - and any install that
        /// has really run Parsek before will have a populated scenario node or a stored
        /// settings key, both of which are read without touching the filesystem.</para>
        /// </summary>
        internal static bool SavesRootHasParsekDirectory(string savesRootPath)
        {
            if (string.IsNullOrEmpty(savesRootPath)) return false;
            try
            {
                if (!Directory.Exists(savesRootPath)) return false;
                string[] saveDirs = Directory.GetDirectories(savesRootPath);
                for (int i = 0; i < saveDirs.Length; i++)
                {
                    if (Directory.Exists(Path.Combine(saveDirs[i], "Parsek")))
                        return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag,
                    $"SavesRootHasParsekDirectory('{savesRootPath}') failed " +
                    $"({ex.GetType().Name}: {ex.Message}) — treating as no saves footprint");
                return false;
            }
        }

        /// <summary>
        /// The live saves root, or null when it cannot be resolved (xUnit / headless,
        /// where <c>KSPUtil.ApplicationRootPath</c> throws). Null makes signal 1 sit out.
        /// </summary>
        private static string SafeSavesRootPath()
        {
            try
            {
                string root = KSPUtil.ApplicationRootPath;
                return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "saves");
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag,
                    $"Saves root unavailable ({ex.GetType().Name}: {ex.Message}) — " +
                    "install saves-footprint signal skipped");
                return null;
            }
        }

        /// <summary>
        /// Footprint signal 3 of design 7.3: true when the store holds at least one
        /// stored key, i.e. Parsek ran on this install before (the strongest cheap
        /// signal, and the only one that needs no filesystem or save access). The Parsek
        /// menus key is left out on purpose: it is bound in the stock main-menu Settings
        /// screen, which a player can use before Parsek ever ran a game.
        /// </summary>
        internal static bool HasAnyStoredValue()
        {
            return storedReadableSidecarMirrors.HasValue
                || storedGhostRenderTracing.HasValue
                || storedMapRenderTracing.HasValue
                || storedLedgerTracing.HasValue
                || storedRenderProbe.HasValue
                || storedVerboseLogging.HasValue
                || storedSamplingDensity.HasValue
                || storedGhostAudioVolume.HasValue
                || storedUiComplexityMode.HasValue
                || storedWarpYear.HasValue
                || storedWarpDay.HasValue
                || storedWarpHour.HasValue
                || storedWarpMinute.HasValue
                || storedWatchOverlayX.HasValue;
        }

        /// <summary>
        /// Records a user-intent setting change and writes it to disk immediately.
        /// Called from the settings UI commit path after the user confirms a new value.
        /// </summary>
        internal static void RecordReadableSidecarMirrors(bool value)
        {
            LoadIfNeeded();
            storedReadableSidecarMirrors = value;
            Save();
        }

        /// <summary>
        /// Records the UI complexity mode (0=Basic, 1=Advanced) and writes it to disk
        /// immediately, mirroring <see cref="RecordReadableSidecarMirrors"/>. Two callers only:
        /// the single setter seam <c>ParsekUI.SetUiComplexityMode</c> (user toggle), and
        /// the persist-on-resolve step of <see cref="ApplyUiComplexityMode"/>.
        ///
        /// <para>Unlike <see cref="RecordReadableSidecarMirrors"/> this guards the xUnit /
        /// non-Unity context where <see cref="KSPUtil.ApplicationRootPath"/> throws
        /// (the <see cref="RecordWarpDate"/> shape), because the first-run resolution
        /// calls it from inside <see cref="ApplyTo"/>, which unit tests drive directly.
        /// The in-memory store is still updated in that case.</para>
        /// </summary>
        internal static void RecordUiComplexityMode(int value)
        {
            try { LoadIfNeeded(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"RecordUiComplexityMode: LoadIfNeeded threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — using in-memory fallback");
            }
            storedUiComplexityMode = value;
            try { Save(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"RecordUiComplexityMode: Save threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — store is in-memory only");
            }
        }

        internal static void RecordGhostRenderTracing(bool value)
            => RecordTracingFlag(ref storedGhostRenderTracing, value, "RecordGhostRenderTracing");

        internal static void RecordMapRenderTracing(bool value)
            => RecordTracingFlag(ref storedMapRenderTracing, value, "RecordMapRenderTracing");

        internal static void RecordLedgerTracing(bool value)
            => RecordTracingFlag(ref storedLedgerTracing, value, "RecordLedgerTracing");

        internal static void RecordRenderProbe(bool value)
            => RecordTracingFlag(ref storedRenderProbe, value, "RecordRenderProbe");

        /// <summary>Records the verbose-logging toggle install-wide (Settings window, SetSetting seam).</summary>
        internal static void RecordVerboseLogging(bool value)
            => RecordValue(ref storedVerboseLogging, value, "RecordVerboseLogging");

        /// <summary>
        /// Records the sample-density preset (0=Low, 1=Medium, 2=High) install-wide. An
        /// out-of-range value is refused with a Warn and leaves the store untouched: the
        /// callers only ever pass an enum-derived or whitelist-checked value, so it can
        /// only be a bug.
        /// </summary>
        internal static void RecordSamplingDensity(int value)
        {
            if (!IsValidSamplingDensity(value))
            {
                ParsekLog.Warn(Tag,
                    $"RecordSamplingDensity: refusing out-of-range value {value.ToString(CultureInfo.InvariantCulture)}");
                return;
            }
            RecordValue(ref storedSamplingDensity, value, "RecordSamplingDensity");
        }

        /// <summary>
        /// Records the ghost audio volume install-wide, clamped to [0, 1]. The Settings
        /// slider calls this once per finished drag rather than every frame (see
        /// <c>SettingsWindowPresentation.ShouldFlushGhostAudioVolume</c>).
        /// </summary>
        internal static void RecordGhostAudioVolume(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                ParsekLog.Warn(Tag, "RecordGhostAudioVolume: refusing a non-finite value");
                return;
            }
            RecordValue(ref storedGhostAudioVolume, ClampGhostAudioVolume(value), "RecordGhostAudioVolume");
        }

        /// <summary>
        /// Records a tracing-flag override and writes it to disk, guarding the xUnit /
        /// non-Unity context where <see cref="KSPUtil.ApplicationRootPath"/> throws.
        /// Folds the three byte-identical RecordGhost/Map/LedgerTracing methods, which
        /// differed only by the backing field (<paramref name="stored"/>) and the
        /// method-name prefix in the SecurityException verbose logs (<paramref name="name"/>).
        /// </summary>
        private static void RecordTracingFlag(ref bool? stored, bool value, string name)
            => RecordValue(ref stored, value, name);

        /// <summary>
        /// Shared body of every guarded Record*: loads the store, skips an unchanged
        /// value (no disk write), updates it, and saves - tolerating the xUnit / non-Unity
        /// context where the file path cannot be resolved (the store stays in memory).
        /// </summary>
        private static void RecordValue<T>(ref T? stored, T value, string name)
            where T : struct, IEquatable<T>
        {
            try { LoadIfNeeded(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"{name}: LoadIfNeeded threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — using in-memory fallback");
            }
            if (stored.HasValue && stored.Value.Equals(value)) return;
            stored = value;
            try { Save(); }
            catch (Exception ex) when (ex is SecurityException || ex is MissingMethodException)
            {
                ParsekLog.Verbose(Tag,
                    $"{name}: Save threw {ex.GetType().Name} " +
                    $"(likely xUnit / non-Unity context: {ex.Message}) — store is in-memory only");
            }
        }

        /// <summary>
        /// Writes the current store to disk via the shared safe-write helper.
        /// </summary>
        private static void Save()
        {
            string path = GetFilePath();
            try
            {
                var root = new ConfigNode(RootNodeName);
                if (storedReadableSidecarMirrors.HasValue)
                    root.AddValue(ReadableSidecarMirrorsKey, storedReadableSidecarMirrors.Value.ToString());
                if (storedGhostRenderTracing.HasValue)
                    root.AddValue(GhostRenderTracingKey, storedGhostRenderTracing.Value.ToString());
                if (storedMapRenderTracing.HasValue)
                    root.AddValue(MapRenderTracingKey, storedMapRenderTracing.Value.ToString());
                if (storedLedgerTracing.HasValue)
                    root.AddValue(LedgerTracingKey, storedLedgerTracing.Value.ToString());
                if (storedRenderProbe.HasValue)
                    root.AddValue(RenderProbeKey, storedRenderProbe.Value.ToString());
                if (storedVerboseLogging.HasValue)
                    root.AddValue(VerboseLoggingKey, storedVerboseLogging.Value.ToString());
                if (storedSamplingDensity.HasValue)
                    root.AddValue(SamplingDensityKey, storedSamplingDensity.Value.ToString(CultureInfo.InvariantCulture));
                if (storedGhostAudioVolume.HasValue)
                    root.AddValue(GhostAudioVolumeKey, storedGhostAudioVolume.Value.ToString("R", CultureInfo.InvariantCulture));
                if (storedUiComplexityMode.HasValue)
                    root.AddValue(UiComplexityModeKey, storedUiComplexityMode.Value.ToString(CultureInfo.InvariantCulture));
                if (storedWarpYear.HasValue)
                    root.AddValue(WarpYearKey, storedWarpYear.Value.ToString(CultureInfo.InvariantCulture));
                if (storedWarpDay.HasValue)
                    root.AddValue(WarpDayKey, storedWarpDay.Value.ToString(CultureInfo.InvariantCulture));
                if (storedWarpHour.HasValue)
                    root.AddValue(WarpHourKey, storedWarpHour.Value.ToString(CultureInfo.InvariantCulture));
                if (storedWarpMinute.HasValue)
                    root.AddValue(WarpMinuteKey, storedWarpMinute.Value.ToString(CultureInfo.InvariantCulture));
                if (storedWatchOverlayX.HasValue && storedWatchOverlayY.HasValue)
                {
                    root.AddValue(WatchOverlayXKey, storedWatchOverlayX.Value.ToString("R", CultureInfo.InvariantCulture));
                    root.AddValue(WatchOverlayYKey, storedWatchOverlayY.Value.ToString("R", CultureInfo.InvariantCulture));
                }
                if (storedToggleMenusKeyPrimary != null && storedToggleMenusKeySecondary != null)
                {
                    root.AddValue(ToggleMenusKeyPrimaryKey, storedToggleMenusKeyPrimary);
                    root.AddValue(ToggleMenusKeySecondaryKey, storedToggleMenusKeySecondary);
                }
                FileIOUtils.SafeWriteConfigNode(root, path, Tag);
                ParsekLog.Verbose(Tag,
                    $"Saved settings to '{path}': writeReadableSidecarMirrors=" +
                    (storedReadableSidecarMirrors.HasValue ? storedReadableSidecarMirrors.Value.ToString() : "<null>") +
                    $" ghostRenderTracing={(storedGhostRenderTracing.HasValue ? storedGhostRenderTracing.Value.ToString() : "<null>")}" +
                    $" mapRenderTracing={(storedMapRenderTracing.HasValue ? storedMapRenderTracing.Value.ToString() : "<null>")}" +
                    $" ledgerTracing={(storedLedgerTracing.HasValue ? storedLedgerTracing.Value.ToString() : "<null>")}" +
                    $" renderProbe={(storedRenderProbe.HasValue ? storedRenderProbe.Value.ToString() : "<null>")}" +
                    $" verboseLogging={(storedVerboseLogging.HasValue ? storedVerboseLogging.Value.ToString() : "<null>")}" +
                    $" samplingDensity={(storedSamplingDensity.HasValue ? storedSamplingDensity.Value.ToString(CultureInfo.InvariantCulture) : "<null>")}" +
                    $" ghostAudioVolume={(storedGhostAudioVolume.HasValue ? storedGhostAudioVolume.Value.ToString("R", CultureInfo.InvariantCulture) : "<null>")}" +
                    $" uiComplexityMode={(storedUiComplexityMode.HasValue ? storedUiComplexityMode.Value.ToString(CultureInfo.InvariantCulture) : "<null>")}" +
                    $" watchOverlay={FormatWatchOverlayPosition("<null>")}" +
                    $" toggleMenusKey={FormatToggleMenusKey("<null>")}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Failed to save settings file '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// Forgets the in-memory store so the next access re-reads the file. The harness's
        /// shared boot calls it between lanes, whose settings sidecar is staged anew.
        /// </summary>
        internal static void ForgetLoadedState()
        {
            storedReadableSidecarMirrors = null;
            storedGhostRenderTracing = null;
            storedMapRenderTracing = null;
            storedLedgerTracing = null;
            storedRenderProbe = null;
            storedVerboseLogging = null;
            storedSamplingDensity = null;
            storedGhostAudioVolume = null;
            storedUiComplexityMode = null;
            storedWarpYear = null;
            storedWarpDay = null;
            storedWarpHour = null;
            storedWarpMinute = null;
            storedWatchOverlayX = null;
            storedWatchOverlayY = null;
            storedToggleMenusKeyPrimary = null;
            storedToggleMenusKeySecondary = null;
            loaded = false;
        }

        /// <summary>
        /// Test-only: clears the static store so LoadIfNeeded re-reads the file.
        /// </summary>
        internal static void ResetForTesting()
        {
            ForgetLoadedState();
            filePathOverrideForTesting = null;
        }

        /// <summary>
        /// Test-only: returns the current stored readable-mirror value (null if unset).
        /// </summary>
        internal static bool? GetStoredReadableSidecarMirrors() => storedReadableSidecarMirrors;

        internal static bool? GetStoredGhostRenderTracing() => storedGhostRenderTracing;

        internal static bool? GetStoredMapRenderTracing() => storedMapRenderTracing;

        internal static bool? GetStoredLedgerTracing() => storedLedgerTracing;

        internal static bool? GetStoredVerboseLogging() => storedVerboseLogging;

        internal static int? GetStoredSamplingDensity() => storedSamplingDensity;

        internal static float? GetStoredGhostAudioVolume() => storedGhostAudioVolume;

        /// <summary>
        /// Test-only: points <see cref="GetFilePath"/> at <paramref name="path"/> (null
        /// restores the live location). <see cref="ResetForTesting"/> clears it.
        /// </summary>
        internal static void SetFilePathOverrideForTesting(string path)
        {
            filePathOverrideForTesting = path;
        }

        /// <summary>Test-only: forgets the in-memory store so the next access re-reads the file, keeping the path override.</summary>
        internal static void ForgetLoadedStateForTesting()
        {
            ForgetLoadedState();
        }

        internal static void SetStoredVerboseLoggingForTesting(bool? value)
        {
            storedVerboseLogging = value;
            loaded = true;
        }

        internal static void SetStoredSamplingDensityForTesting(int? value)
        {
            storedSamplingDensity = value;
            loaded = true;
        }

        internal static void SetStoredGhostAudioVolumeForTesting(float? value)
        {
            storedGhostAudioVolume = value;
            loaded = true;
        }

        /// <summary>
        /// Test-only: the stored UI complexity mode as a raw int, null when the install
        /// has never resolved one. Null is the state that lets first-run resolution run.
        /// </summary>
        internal static int? GetStoredUiComplexityMode() => storedUiComplexityMode;

        internal static int? GetStoredWarpYear() => storedWarpYear;
        internal static int? GetStoredWarpDay() => storedWarpDay;
        internal static int? GetStoredWarpHour() => storedWarpHour;
        internal static int? GetStoredWarpMinute() => storedWarpMinute;

        /// <summary>Test-only: sets (or, with nulls, clears) the stored Watching box position.</summary>
        internal static void SetStoredWatchOverlayPositionForTesting(float? x, float? y)
        {
            storedWatchOverlayX = x;
            storedWatchOverlayY = y;
            loaded = true;
        }

        /// <summary>Test-only: directly sets the stored warp inputs without disk I/O.</summary>
        internal static void SetStoredWarpDateForTesting(int? year, int? day, int? hour, int? minute)
        {
            storedWarpYear = year;
            storedWarpDay = day;
            storedWarpHour = hour;
            storedWarpMinute = minute;
            loaded = true;
        }

        /// <summary>
        /// Test-only: directly sets the stored readable-mirror value without disk I/O.
        /// Marks the store as loaded so LoadIfNeeded doesn't clobber it.
        /// </summary>
        internal static void SetStoredReadableSidecarMirrorsForTesting(bool? value)
        {
            storedReadableSidecarMirrors = value;
            loaded = true;
        }

        internal static void SetStoredGhostRenderTracingForTesting(bool? value)
        {
            storedGhostRenderTracing = value;
            loaded = true;
        }

        internal static void SetStoredMapRenderTracingForTesting(bool? value)
        {
            storedMapRenderTracing = value;
            loaded = true;
        }

        internal static void SetStoredLedgerTracingForTesting(bool? value)
        {
            storedLedgerTracing = value;
            loaded = true;
        }

        internal static bool? GetStoredRenderProbeForTesting() => storedRenderProbe;

        internal static void SetStoredRenderProbeForTesting(bool? value)
        {
            storedRenderProbe = value;
            loaded = true;
        }

        /// <summary>
        /// Test-only: sets the stored UI complexity mode without disk I/O. Passing null
        /// marks the store loaded with NO mode key, which is exactly the state that lets
        /// the first-run footprint resolution run.
        /// </summary>
        internal static void SetStoredUiComplexityModeForTesting(int? value)
        {
            storedUiComplexityMode = value;
            loaded = true;
        }
    }
}
