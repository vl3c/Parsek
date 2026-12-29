using System;
using System.Collections;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Parsek.TestCommands
{
    /// <summary>What the automation does with one of a rewatch's own scene loads (<c>Rewatch op=start hold=</c>).</summary>
    internal enum HeldLoadMode
    {
        None,
        /// <summary>Hold the flight start's load, save the game meanwhile, repeat the load.</summary>
        Repeat,
        /// <summary>Hold the flight start's load and never repeat it; the Entering bound is shortened.</summary>
        Drop,
        /// <summary>As Drop, with the FLIGHT scene already loading and not activated: it comes up late.</summary>
        Late,
        /// <summary>Hold the return's Space Center load and never repeat it.</summary>
        Return,
    }

    /// <summary>
    /// Automation only: stands in for a mod that holds a scene load back and repeats it after its
    /// own transition (a <c>HighLogic.LoadScene</c> prefix that refuses the first call), so the
    /// lanes prove a Mission Rewatch survives one with no such mod installed. Runs before every
    /// other prefix, as such a mod's does before Parsek's last-running gate, and holds nothing
    /// until <c>Rewatch op=start hold=</c> arms it for one load.
    ///
    /// <para>Inert in a player build: <see cref="Prepare"/> reads the env var the seam addon reads
    /// and answers false unless it is the literal <c>1</c>, so Harmony applies no patch.</para>
    /// </summary>
    [HarmonyPatch(typeof(HighLogic), nameof(HighLogic.LoadScene), new[] { typeof(GameScenes) })]
    internal static class AutomationHeldLoadPatch
    {
        private const string Tag = "TestCommands";
        /// <summary>Real seconds a held load waits before it is repeated.</summary>
        internal const float HoldSeconds = 8f;
        /// <summary>The Entering bound, in real seconds, while the held flight start is never repeated.</summary>
        internal const double DropBoundSeconds = 20.0;

        private static HeldLoadMode armed = HeldLoadMode.None;

        internal static void Arm(HeldLoadMode mode)
        {
            armed = mode;
            if (mode != HeldLoadMode.None)
                ParsekLog.Info(Tag, "held load armed mode=" + mode);
        }

        /// <summary>Pure: the armed mode holds this load (one load, then it is disarmed).</summary>
        internal static bool ShouldHold(HeldLoadMode mode, GameScenes scene, RewatchState state)
        {
            switch (mode)
            {
                case HeldLoadMode.Repeat:
                case HeldLoadMode.Drop:
                case HeldLoadMode.Late:
                    return scene == GameScenes.FLIGHT && state == RewatchState.Entering;
                case HeldLoadMode.Return:
                    return scene == GameScenes.SPACECENTER && state == RewatchState.Returning;
                default:
                    return false;
            }
        }

        static bool Prepare()
        {
            return ParsekTestCommandAddon.IsArmed(
                Environment.GetEnvironmentVariable(ParsekTestCommandAddon.EnvVarName));
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        static bool Prefix(GameScenes scene)
        {
            if (!ShouldHold(armed, scene, RewatchSession.State))
                return true;
            HeldLoadMode mode = armed;
            armed = HeldLoadMode.None;
            ParsekLog.Info(Tag, "held load: refused dest=" + scene + " mode=" + mode
                + (mode == HeldLoadMode.Repeat ? ", repeated later" : ", never repeated"));
            Hold(mode, scene);
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Hold(HeldLoadMode mode, GameScenes scene)
        {
            switch (mode)
            {
                case HeldLoadMode.Repeat:
                    ParsekTestCommandAddon.Instance.StartCoroutine(RepeatLater(scene));
                    break;
                case HeldLoadMode.Return:
                    ParsekTestCommandAddon.Instance.StartCoroutine(SaveInTheReturnHold());
                    break;
                case HeldLoadMode.Drop:
                    RewatchSession.EnteringOuterTimeoutForTesting = DropBoundSeconds;
                    break;
                case HeldLoadMode.Late:
                    RewatchSession.EnteringOuterTimeoutForTesting = DropBoundSeconds;
                    AsyncOperation late = SceneManager.LoadSceneAsync((int)scene);
                    late.allowSceneActivation = false;
                    break;
            }
        }

        // What a click on a Space Center building does first: stock saves, then asks for its scene.
        private static IEnumerator SaveInTheReturnHold()
        {
            yield return new WaitForSecondsRealtime(HoldSeconds / 2f);
            string written = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            ParsekLog.Info(Tag, "held load: save asked for in the return's hold written=" + !string.IsNullOrEmpty(written));
        }

        private static IEnumerator RepeatLater(GameScenes scene)
        {
            float before = Time.timeScale;
            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(HoldSeconds / 2f);
            // A save made in the hold builds a new flight state, without the visit's drone.
            GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            ParsekLog.Info(Tag, "held load: game saved in the hold");
            yield return new WaitForSecondsRealtime(HoldSeconds / 2f);
            Time.timeScale = before;
            ParsekLog.Info(Tag, "held load: repeated dest=" + scene);
            HighLogic.LoadScene(scene);
        }
    }
}
