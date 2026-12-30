using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The one game-mode predicate: Parsek runs in SANDBOX, CAREER and SCIENCE_SANDBOX
    /// games and is inert in every other <see cref="Game.Modes"/> member - Making History
    /// missions (MISSION), the mission builder (MISSION_BUILDER) and stock training /
    /// scenario saves (SCENARIO, SCENARIO_NON_RESUMABLE) - plus any mode a future KSP adds
    /// (fail-closed). Owner ruling S9 (2026-09-26, todo KSP-SETTINGS-AUDIT-2026-09-26):
    /// scripted mission and scenario games own their own facility locks, recovery rules and
    /// end dialogs, so Parsek must not record, play ghosts, draw map presence, rewind,
    /// capture or patch the ledger, block stock controls, or show its toolbar button there.
    ///
    /// Stock never adds <see cref="ParsekScenario"/> to those games
    /// (<c>ScenarioCreationOptions.AddToAllGames</c> = 126 carries no mission flag, and
    /// <c>GamePersistence.CreateNewGame</c> / <c>UpdateScenarioModules</c> have no SCENARIO
    /// branch), but the KSPAddon controllers and the Harmony patches run in every game, and
    /// Parsek's static stores still hold the previously loaded career when a mission loads.
    /// Every entry point therefore reads this gate itself.
    ///
    /// The live read is a field read on <c>HighLogic.CurrentGame</c>, cheap enough for the
    /// per-physics-frame patch. No current game (main menu, xUnit) reads as NOT inert, so
    /// behavior there is unchanged.
    ///
    /// <para>The same gate also holds Parsek inert in an ACTIVE game mode while the current
    /// save has no pre-Parsek backup because the first-contact backup failed
    /// (<see cref="PreParsekBackup"/> backup hold, owner ruling 2026-11-06: Parsek never
    /// changes a save it could not back up). The hold reuses this whole contract, so every
    /// entry point that keeps a mission game untouched keeps a held save untouched too, and
    /// the held save's Parsek node round-trips as the empty node KSP injected, which is what
    /// lets the next load from the main menu retry the backup.</para>
    ///
    /// <para>Third reason: the save is off the Parsek timeline after a confirmed cheat teleport
    /// (<see cref="OffTimelineMode"/>, design-teleport-test-mode.md). Keyed by save folder like
    /// the hold, set and cleared by <c>ParsekScenario.OnLoad</c> and cleared at the main menu.</para>
    /// </summary>
    internal static class ParsekGameModeGate
    {
        internal const string Tag = "GameModeGate";

        /// <summary>Test seam: when set, replaces the live <c>HighLogic.CurrentGame.Mode</c> read.</summary>
        internal static Game.Modes? ModeOverrideForTesting;

        /// <summary>Test seam: when set, replaces the live <c>HighLogic.LoadedScene</c> read in the log key.</summary>
        internal static GameScenes? SceneOverrideForTesting;

        /// <summary>Test seam: when non-null, replaces the live <c>HighLogic.SaveFolder</c> read.</summary>
        internal static string SaveFolderOverrideForTesting;

        private static bool anyInertLogged;
        private static object lastLoggedGame;
        private static Game.Modes lastLoggedMode;
        private static GameScenes lastLoggedScene;

        /// <summary>True for the game modes Parsek runs in (SANDBOX, CAREER, SCIENCE_SANDBOX).</summary>
        internal static bool IsActiveMode(Game.Modes mode)
        {
            switch (mode)
            {
                case Game.Modes.SANDBOX:
                case Game.Modes.CAREER:
                case Game.Modes.SCIENCE_SANDBOX:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Human-readable reason Parsek is inert in <paramref name="mode"/>, or null when the
        /// mode is active.
        /// </summary>
        internal static string InertReason(Game.Modes mode)
        {
            switch (mode)
            {
                case Game.Modes.SANDBOX:
                case Game.Modes.CAREER:
                case Game.Modes.SCIENCE_SANDBOX:
                    return null;
                case Game.Modes.MISSION:
                    return "Making History mission";
                case Game.Modes.MISSION_BUILDER:
                    return "Making History mission builder";
                case Game.Modes.SCENARIO:
                    return "stock scenario save";
                case Game.Modes.SCENARIO_NON_RESUMABLE:
                    return "stock training / non-resumable scenario";
                default:
                    return "unknown game mode";
            }
        }

        /// <summary>
        /// Pure log-line builder for the one Info line an inert scene or load writes.
        /// </summary>
        internal static string FormatInertLogLine(Game.Modes mode, GameScenes scene, string site)
        {
            return "Parsek inert: game mode " + mode + " (" + InertReason(mode) + ")"
                + " scene=" + scene
                + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                + " - no recording, ghost playback, map presence, rewind / re-fly,"
                + " ledger capture or patching, stock-control blocks or toolbar button"
                + " in this game";
        }

        /// <summary>
        /// Pure log-line builder for the one Info line a scene or load writes while the
        /// backup hold keeps Parsek inert in an active game mode.
        /// </summary>
        internal static string FormatBackupHoldLogLine(string saveFolder, GameScenes scene, string site)
        {
            return FormatBackupHoldLogLine(saveFolder, scene, site, PreParsekBackup.HoldKind.BackupFailed);
        }

        /// <summary>
        /// The hold's log line for <paramref name="kind"/>: a failed backup, a Cold load that
        /// threw before every store loaded (its node is saved back as loaded), or a pre-Parsek
        /// backup folder (its node is saved back as loaded).
        /// </summary>
        internal static string FormatBackupHoldLogLine(
            string saveFolder, GameScenes scene, string site, PreParsekBackup.HoldKind kind)
        {
            if (kind == PreParsekBackup.HoldKind.BackupFolder)
                return "Parsek inert: save '" + (saveFolder ?? "") + "' is a pre-Parsek backup"
                    + " (" + PreParsekBackup.SentinelName + ")"
                    + " scene=" + scene
                    + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                    + " - Parsek saves the save's Parsek node back as loaded and changes nothing"
                    + " (delete " + PreParsekBackup.SentinelName + " from the folder to use Parsek in it)";
            if (kind == PreParsekBackup.HoldKind.LoadFault)
                return "Parsek inert: save '" + (saveFolder ?? "") + "' did not finish loading"
                    + " (a load error)"
                    + " scene=" + scene
                    + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                    + " - Parsek saves the save's Parsek data back as loaded and changes nothing"
                    + " (load the save again from the main menu to retry)";
            return "Parsek inert: save '" + (saveFolder ?? "") + "' has no pre-Parsek backup"
                + " (the first-time backup failed)"
                + " scene=" + scene
                + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                + " - Parsek changes nothing in this save until a backup succeeds"
                + " (load the save again from the main menu to retry)";
        }

        /// <summary>
        /// Live gate without logging, for sites that read it more than once per frame
        /// after an entry point already logged. Null current game reads as not inert.
        /// </summary>
        internal static bool IsInertForCurrentGame
        {
            get
            {
                Game.Modes mode;
                object gameToken;
                return TryReadCurrentMode(out mode, out gameToken) && IsInertInMode(mode);
            }
        }

        /// <summary>
        /// The live gate for a game of <paramref name="mode"/> in the current save folder, for a
        /// caller that holds a game which is not <c>HighLogic.CurrentGame</c> yet (the race gate at
        /// a scene request). No logging.
        /// </summary>
        internal static bool IsInertInMode(Game.Modes mode)
        {
            return !IsActiveMode(mode)
                || IsBackupHoldActiveForCurrentSave(out _)
                || IsOffTimelineForCurrentSave(out _);
        }

        /// <summary>
        /// True when the current game runs in a mode Parsek runs in (no logging). False with no
        /// current game.
        /// </summary>
        internal static bool IsCurrentGameActiveMode
        {
            get
            {
                Game.Modes mode;
                object gameToken;
                return TryReadCurrentMode(out mode, out gameToken) && IsActiveMode(mode);
            }
        }

        /// <summary>
        /// True when the off-timeline state (teleport test mode) names the current save folder.
        /// The common case (nothing off) is one null check.
        /// </summary>
        internal static bool IsOffTimelineForCurrentSave(out string saveFolder)
        {
            saveFolder = null;
            if (!OffTimelineMode.IsAnyActive)
                return false;
            saveFolder = ReadSaveFolder();
            return OffTimelineMode.IsActiveFor(saveFolder);
        }

        /// <summary>
        /// True when the pre-Parsek backup hold names the current save folder. The common
        /// case (no hold armed) is one null check, so the per-frame callers pay nothing.
        /// </summary>
        internal static bool IsBackupHoldActiveForCurrentSave(out string saveFolder)
        {
            saveFolder = null;
            if (!PreParsekBackup.IsAnyHoldArmed)
                return false;
            saveFolder = ReadSaveFolder();
            return PreParsekBackup.IsHoldActiveFor(saveFolder);
        }

        /// <summary>
        /// The entry-point gate: true when the current game's mode is inert. The first
        /// caller per (game instance, mode, scene) writes one Info line naming the mode,
        /// the reason and the calling site; later callers in the same scene stay silent,
        /// so a per-frame patch can call this without log spam.
        /// </summary>
        internal static bool CheckInert(string site)
        {
            Game.Modes mode;
            object gameToken;
            if (!TryReadCurrentMode(out mode, out gameToken))
                return false;
            if (IsActiveMode(mode))
                return CheckBackupHold(site, gameToken) || CheckOffTimeline(site, gameToken);

            GameScenes scene = ReadLoadedScene();
            if (!anyInertLogged
                || !ReferenceEquals(gameToken, lastLoggedGame)
                || mode != lastLoggedMode
                || scene != lastLoggedScene)
            {
                anyInertLogged = true;
                lastLoggedGame = gameToken;
                lastLoggedMode = mode;
                lastLoggedScene = scene;
                ParsekLog.Info(Tag, FormatInertLogLine(mode, scene, site));
            }
            return true;
        }

        private static bool anyHoldLogged;
        private static object lastHoldLoggedGame;
        private static GameScenes lastHoldLoggedScene;

        private static bool CheckBackupHold(string site, object gameToken)
        {
            string saveFolder;
            if (!IsBackupHoldActiveForCurrentSave(out saveFolder))
                return false;
            GameScenes scene = ReadLoadedScene();
            if (!anyHoldLogged
                || !ReferenceEquals(gameToken, lastHoldLoggedGame)
                || scene != lastHoldLoggedScene)
            {
                anyHoldLogged = true;
                lastHoldLoggedGame = gameToken;
                lastHoldLoggedScene = scene;
                ParsekLog.Info(Tag, FormatBackupHoldLogLine(saveFolder, scene, site, PreParsekBackup.HeldKind));
            }
            return true;
        }

        // Shares the hold's log-once latch: the two reasons never name one save at once (the
        // hold is checked first), and either one logs once per game instance and scene.
        private static bool CheckOffTimeline(string site, object gameToken)
        {
            string saveFolder;
            if (!IsOffTimelineForCurrentSave(out saveFolder))
                return false;
            GameScenes scene = ReadLoadedScene();
            if (!anyHoldLogged
                || !ReferenceEquals(gameToken, lastHoldLoggedGame)
                || scene != lastHoldLoggedScene)
            {
                anyHoldLogged = true;
                lastHoldLoggedGame = gameToken;
                lastHoldLoggedScene = scene;
                ParsekLog.Info(Tag, OffTimelineMode.FormatGateLogLine(
                    saveFolder, OffTimelineMode.ActiveReturnSave, scene, site, OffTimelineMode.ActiveCause));
            }
            return true;
        }

        internal static void ResetForTesting()
        {
            ModeOverrideForTesting = null;
            SceneOverrideForTesting = null;
            SaveFolderOverrideForTesting = null;
            anyHoldLogged = false;
            lastHoldLoggedGame = null;
            lastHoldLoggedScene = default(GameScenes);
            PreParsekBackup.ResetHoldForTesting();
            OffTimelineMode.ResetForTesting();
            anyInertLogged = false;
            lastLoggedGame = null;
            lastLoggedMode = default(Game.Modes);
            lastLoggedScene = default(GameScenes);
        }

        private static readonly object OverrideGameToken = new object();

        private static bool TryReadCurrentMode(out Game.Modes mode, out object gameToken)
        {
            if (ModeOverrideForTesting.HasValue)
            {
                mode = ModeOverrideForTesting.Value;
                gameToken = OverrideGameToken;
                return true;
            }
            try
            {
                return ReadLiveModeCore(out mode, out gameToken);
            }
            catch (Exception)
            {
                mode = default(Game.Modes);
                gameToken = null;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadLiveModeCore(out Game.Modes mode, out object gameToken)
        {
            Game game = HighLogic.CurrentGame;
            if (game == null)
            {
                mode = default(Game.Modes);
                gameToken = null;
                return false;
            }
            mode = game.Mode;
            gameToken = game;
            return true;
        }

        /// <summary>The save folder the gate judges by: <c>HighLogic.SaveFolder</c>, null when there is none.</summary>
        internal static string ReadSaveFolder()
        {
            if (SaveFolderOverrideForTesting != null)
                return SaveFolderOverrideForTesting;
            try
            {
                return ReadLiveSaveFolderCore();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadLiveSaveFolderCore()
        {
            return HighLogic.SaveFolder;
        }

        private static GameScenes ReadLoadedScene()
        {
            if (SceneOverrideForTesting.HasValue)
                return SceneOverrideForTesting.Value;
            try
            {
                return ReadLiveSceneCore();
            }
            catch (Exception)
            {
                return default(GameScenes);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameScenes ReadLiveSceneCore()
        {
            return HighLogic.LoadedScene;
        }
    }
}
