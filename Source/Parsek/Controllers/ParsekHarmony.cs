using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Patches;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Harmony patcher entry point. Runs once at game startup and applies
    /// all Harmony patches in this assembly.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class ParsekHarmony : MonoBehaviour
    {
        private static bool initialized;

        /// <summary>Parsek's Harmony id: the startup sweep's, and the FrameProbe window's stock
        /// timing patches (<c>StockCostTimers</c>), which remove only their own patch methods.</summary>
        internal const string HarmonyId = "com.parsek.mod";

        /// <summary>
        /// The stable SessionStart message body (without the <c>[Parsek][LEVEL][Sub]</c>
        /// prefix). Load-bearing contract, exactly like
        /// <c>TestCommandMissionMark.FormatMarkMessage</c>: the session-marker rule in
        /// <c>ParsekLogContractChecker</c> (SES-001 / SES-002), <c>ParsekKspLogParser</c>'s
        /// latest-session split, and the harness log fixtures all match
        /// <c>^SessionStart runUtc=&lt;digits&gt;$</c>. The in-game SES-002 cell validates
        /// THIS formatter's output rather than a string it builds itself, so a drift here
        /// reds the contract test instead of sailing past it.
        /// </summary>
        internal static string FormatSessionStartMessage(long runUtcSeconds)
            => "SessionStart runUtc=" + runUtcSeconds.ToString(CultureInfo.InvariantCulture);

        void Awake()
        {
            if (initialized)
            {
                // Stock's Database reload re-creates every startup addon (StartupAddonDuplicate).
                StartupAddonDuplicate.Log("Harmony", "Awake called after initialization; skipping duplicate PatchAll");
                Destroy(gameObject);
                return;
            }

            // Earliest scene-independent Parsek entry point: this addon is
            // [KSPAddon(Startup.Instantly, once: true)], so it runs at game load before any
            // scene exists and therefore before ParsekScenario.OnAwake/OnLoad in EVERY
            // scene that can load recordings. Recording.StampTerminalState needs the
            // crew-end-state observer in place before the first recording is stamped, and
            // KerbalsModule's static constructor alone would not run until something first
            // touched that type - which a save load can reach only after stamping.
            KerbalsModule.EnsureTerminalStampObserverInstalled();
            EscapingEnding.ReadBodiesFrom(RecordingOptimizer.ResolveBodyFacts);

            var assembly = typeof(ParsekHarmony).Assembly;
            var harmony = new Harmony(HarmonyId);

            var failedPatchNames = new List<string>();
            int applied = ApplyPatches(harmony, PatchClasses(assembly, whenAGameIsUp: false), failedPatchNames);
            int failed = failedPatchNames.Count;
            LastAppliedPatchCount = applied;
            LastFailedPatchNames = failedPatchNames.AsReadOnly();

            initialized = true;
            instance = this;
            DontDestroyOnLoad(gameObject);
            GameEvents.onLevelWasLoadedGUIReady.Add(ApplyPatchesOnceAGameIsUp);
            ParsekLog.Info("Init",
                FormatSessionStartMessage(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            ParsekLog.Info("Harmony", $"Harmony patches applied: {applied} succeeded, {failed} failed");
            if (TrajectoryBoundsMemo.Usable)
                ParsekLog.Info("Init", "Recording bounds are kept between frames: listCounter=usable");
            else
                ParsekLog.Warn("Init", "Recording bounds are worked out on every read: listCounter=unusable");

            StartupNotices.Enqueue(StartupNotices.BuildPatchFailureNotice(applied + failed, failedPatchNames));
            CheckInstallLocation();
            SettledSceneNotices.InstallPoster(StartNoticePoster);
            if (StartupNotices.PendingCount > 0)
                StartNoticePoster();
        }

        /// <summary>The patch classes of the startup sweep, or those that wait for a game
        /// (<see cref="PatchWhenAGameIsUpAttribute"/>).</summary>
        internal static List<Type> PatchClasses(System.Reflection.Assembly assembly, bool whenAGameIsUp)
        {
            return assembly.GetTypes()
                .Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0
                    && t.IsDefined(typeof(PatchWhenAGameIsUpAttribute), false) == whenAGameIsUp)
                .ToList();
        }

        // Stock starts a scene's addons when Unity has loaded it and fires this event a frame later,
        // so a mod's own addon has run its Awake.
        private void ApplyPatchesOnceAGameIsUp(GameScenes scene)
        {
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT) return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(ApplyPatchesOnceAGameIsUp);
            var failed = new List<string>();
            int applied = ApplyPatches(new Harmony(HarmonyId),
                PatchClasses(typeof(ParsekHarmony).Assembly, whenAGameIsUp: true), failed);
            LastAppliedPatchCount += applied;
            LastFailedPatchNames = LastFailedPatchNames.Concat(failed).ToList().AsReadOnly();
            ParsekLog.Info("Harmony", $"Harmony patches applied once a game is up: {applied} succeeded, {failed.Count} failed");
            if (failed.Count == 0) return;
            StartupNotices.Enqueue(StartupNotices.BuildPatchFailureNotice(applied + failed.Count, failed));
            StartNoticePoster();
        }

        /// <summary>Patch classes applied by this process's sweeps (read by the in-game check).</summary>
        internal static int LastAppliedPatchCount { get; private set; }

        /// <summary>Patch classes that failed in this process's sweeps.</summary>
        internal static IReadOnlyList<string> LastFailedPatchNames { get; private set; } = new string[0];

        /// <summary>
        /// Applies each patch class on its own so one failure does not block the rest.
        /// Returns the applied count and appends every failed class name to
        /// <paramref name="failedPatchNames"/>. A class whose <c>Prepare()</c> answers false
        /// (an optional mod that is absent) counts as applied with zero targets.
        /// </summary>
        internal static int ApplyPatches(Harmony harmony, IEnumerable<Type> patchTypes, List<string> failedPatchNames)
        {
            int applied = 0;
            foreach (var patchType in patchTypes)
            {
                try
                {
                    var replacements = harmony.CreateClassProcessor(patchType).Patch();
                    applied++;
                    // One line per patch class, so a lane can prove a given patch really
                    // reached its stock target in this session (not just that it compiled).
                    ParsekLog.Verbose("Harmony", $"Harmony patch applied: {patchType.Name} " +
                        $"targets={(replacements != null ? replacements.Count : 0)}");
                }
                catch (Exception ex)
                {
                    failedPatchNames.Add(StartupNotices.PatchClassKey(patchType));
                    ParsekLog.Error("Harmony", $"Failed to apply patch {patchType.Name}: {ex.Message}");
                }
            }
            return applied;
        }

        /// <summary>Full file paths of the loaded assemblies that are Parsek.</summary>
        internal static List<string> CollectLoadedParsekDllPaths()
        {
            var parsekAssembly = typeof(ParsekHarmony).Assembly;
            var paths = new List<string>();
            foreach (var loaded in AssemblyLoader.loadedAssemblies)
            {
                if (loaded == null)
                    continue;
                bool isParsek = loaded.assembly == parsekAssembly
                    || string.Equals(loaded.name, "Parsek", StringComparison.Ordinal);
                if (isParsek && !string.IsNullOrEmpty(loaded.path))
                    paths.Add(Path.GetFullPath(loaded.path));
            }
            return paths;
        }

        /// <summary>The GameData directory as a full path (ApplicationRootPath carries a "..").</summary>
        internal static string ResolveGameDataDir()
        {
            return Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath ?? "", "GameData"));
        }

        private static void CheckInstallLocation()
        {
            try
            {
                var paths = CollectLoadedParsekDllPaths();
                string gameDataDir = ResolveGameDataDir();
                string notice = StartupNotices.EvaluateInstallLocation(paths, gameDataDir);
                if (notice == null)
                {
                    ParsekLog.Verbose("Init", $"Install location OK: {string.Join(", ", paths)}");
                    return;
                }
                ParsekLog.Warn("Init", $"Install location problem: {notice} " +
                    $"(paths={string.Join(", ", paths)}, gameData={gameDataDir})");
                StartupNotices.Enqueue(notice);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Init", $"Install location check skipped: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // KSP clears screen messages on every level load and drops posts from the load
        // REQUEST (which already sets LoadedScene) until the level finishes loading, so
        // wait until one playable scene has stayed current for a few seconds, then keep a
        // notice queued until stock actually accepts it.
        private IEnumerator PostStartupNoticesWhenSceneSettles()
        {
            noticePosterRunning = true;
            var poster = new StartupNoticePoster();
            while (!poster.Tick(HighLogic.LoadedScene, ScreenMessages.Instance != null,
                Time.realtimeSinceStartup, ParsekLog.TryScreenMessage))
            {
                yield return null;
            }
            noticePosterRunning = false;
        }

        private static ParsekHarmony instance;
        private static bool noticePosterRunning;

        private static void StartNoticePoster()
        {
            if (instance != null && !noticePosterRunning)
                instance.StartCoroutine(instance.PostStartupNoticesWhenSceneSettles());
        }

        /// <summary>
        /// Posts a one-shot notice for an EVENT found during a load (a save load runs inside a
        /// scene load, when stock drops screen messages): queues it with the startup notices and
        /// makes sure this process-lifetime addon's poster is running, so it posts once the next
        /// playable scene settles. Without the addon it posts directly.
        /// </summary>
        internal static void QueueNoticeForSettledScene(string notice) => QueueNoticeWhileWanted(notice, null);

        /// <summary><see cref="QueueNoticeForSettledScene"/> for a notice the wait can overtake:
        /// <paramref name="stillWanted"/> is asked when it is about to post, and false drops it.</summary>
        internal static void QueueNoticeWhileWanted(string notice, System.Func<GameScenes, bool> stillWanted)
        {
            if (string.IsNullOrEmpty(notice))
                return;
            if (instance == null)
            {
                ParsekLog.Warn("Init", "Notice host missing; posting the notice directly: " + notice);
                ParsekLog.ScreenMessage(notice, StartupNotices.NoticeDurationSeconds);
                return;
            }
            SettledSceneNotices.Enqueue(new SettledSceneNotice(
                notice, StartupNotices.NoticeDurationSeconds, stillWanted));
            StartNoticePoster();
            ParsekLog.Verbose("Init", "Notice queued for the next settled scene: " + notice);
        }

        // This addon is DontDestroyOnLoad and lives for the whole process, so it is the one
        // Parsek object guaranteed to receive OnApplicationQuit, which Unity delivers before it
        // starts destroying scene objects.
        void OnApplicationQuit()
        {
            ParsekProcess.MarkApplicationQuitting("OnApplicationQuit");
            // A running Mission Rewatch puts the save back before the game closes
            // (design-mission-rewatch.md 6.1 Quit); stock saves nothing on quit.
            try
            {
                RewatchHooks.CallApplicationQuit();
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn("Rewatch", "quit restore threw " + ex.GetType().Name + ": " + ex.Message
                    + "; the next start puts the save back");
            }
            // While the scene is intact: the OnDestroy-time ghost removal that follows stands
            // down, and stock must not retarget off a dying ghost into a torn-down KnowledgeBase.
            GhostMapPresence.RetargetPlanetariumCameraOffGhostMapVessels("application-quit");
        }
    }
}
