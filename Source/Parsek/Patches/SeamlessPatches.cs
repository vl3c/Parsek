using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Parsek.Display;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// The mod Seamless, read from version 1.4.0.0. Its prefix on <c>HighLogic.LoadScene</c> refuses
    /// nearly every scene load, flies the camera with the game clock stopped and repeats the load
    /// seconds later; a switch to a far ship it does in place, without the scene reload stock does.
    /// Three kinds of loads cannot wait and go through at once, as without the mod: a load Parsek
    /// answers with the Merge / Discard question (it would stand behind the mod's picture) and the
    /// load after the answer, a load of a Mission Rewatch or a Re-Fly, and a ship switch, whose
    /// recording is already closed for the reload. All other camera moves stay: Parsek waits for
    /// the repeated load itself (<see cref="NoSaveSceneExit"/>, <see cref="StockActionIntentLoadTie"/>).
    /// While the mod flies the Tracking Station's camera it hides KSP's orbit lines; Parsek's own
    /// follow through <see cref="MapPictureHold"/>.
    /// </summary>
    internal static class Seamless
    {
        internal const string Tag = "Seamless";
        internal const string TransitionsTypeName = "Seamless.Transitions";
        /// <summary>Its answer to one load: false holds it.</summary>
        internal const string AllowLoadSceneMethod = "AllowLoadScene";
        /// <summary>Its answer to a switch to a ship that is not loaded: true does it in place.</summary>
        internal const string TakeOverSwitchMethod = "TakeOverSwitch";
        internal const string InstanceField = "instance";
        internal const string PhaseField = "phase";
        internal const string BypassField = "bypass";
        internal const string IdlePhase = "Idle";
        internal const string LoadingPhase = "Loading";
        internal const string RevealPhase = "Reveal";

        internal const string ReasonRewatch = "rewatch";
        internal const string ReasonReFly = "refly-start";
        internal const string ReasonShipSwitch = "ship-switch";
        internal const string ReasonAnswered = "merge-question-answered";
        internal const string ReasonQuestion = "merge-question";

        /// <summary>Test seam for the current frame (Unity's <c>Time.frameCount</c> otherwise).</summary>
        internal static Func<int> FrameForTesting;

        private static int reloadSwitchFrame = -1;

        internal static MethodBase Resolve(Type transitions, string method)
        {
            if (transitions == null)
                return null;
            Type[] args = method == AllowLoadSceneMethod
                ? new[] { typeof(GameScenes) }
                : new[] { typeof(Vessel), typeof(bool) };
            MethodInfo found = AccessTools.DeclaredMethod(transitions, method, args);
            return found != null && found.IsStatic && found.ReturnType == typeof(bool) ? found : null;
        }

        internal static bool CanPatch(string method, string withoutIt)
        {
            Type transitions = AccessTools.TypeByName(TransitionsTypeName);
            if (transitions == null)
                return false;
            if (Resolve(transitions, method) != null && HasStateFields(transitions))
                return true;
            ParsekLog.Warn(Tag, "Seamless has another shape than the version read (" + method + "): " + withoutIt);
            return false;
        }

        private static bool HasStateFields(Type transitions)
        {
            return AccessTools.DeclaredField(transitions, InstanceField) != null
                && AccessTools.DeclaredField(transitions, PhaseField) != null
                && AccessTools.DeclaredField(transitions, BypassField) != null;
        }

        /// <summary>
        /// Pure: why this load goes through at once, or null when the mod may hold it. The questions
        /// are asked in turn, only as far as needed.
        /// </summary>
        internal static string Decide(GameScenes scene, Func<bool> rewatchRunning, Func<bool> answered,
            Func<bool> reFlyStarting, Func<bool> shipSwitch, Func<bool> asksFirst)
        {
            if (rewatchRunning())
                return ReasonRewatch;
            if (answered())
                return ReasonAnswered;
            if (scene == GameScenes.FLIGHT)
            {
                if (reFlyStarting())
                    return ReasonReFly;
                return shipSwitch() ? ReasonShipSwitch : null;
            }
            return asksFirst() ? ReasonQuestion : null;
        }

        /// <summary>
        /// Whether the mod is about to decide on a new load. While it repeats a load of its own
        /// (its bypass flag) or is already moving the camera, its own answer stands: a load let
        /// through there would run twice.
        /// </summary>
        internal static bool DecidesNow(Type transitions)
        {
            object instance = AccessTools.DeclaredField(transitions, InstanceField).GetValue(null);
            if (ReferenceEquals(instance, null) || (bool)AccessTools.DeclaredField(transitions, BypassField).GetValue(null))
                return false;
            object phase = AccessTools.DeclaredField(transitions, PhaseField).GetValue(instance);
            return phase != null && phase.ToString() == IdlePhase;
        }

        /// <summary>
        /// What the mod hides now. Its camera flight ends with a still picture over the screen
        /// (Loading), which dissolves over the new scene (Reveal): the Tracking Station's lines are
        /// meant to come in with that, so they are off only before. Marks painted over the screen lie
        /// above the still picture too and wait, as the interface does, until the mod is done.
        /// </summary>
        internal static MapPictureHold.MapHoldAnswer ReadMapHold(Type transitions)
        {
            var state = new MapPictureHold.MapHoldAnswer();
            try
            {
                object instance = AccessTools.DeclaredField(transitions, InstanceField).GetValue(null);
                if (ReferenceEquals(instance, null))
                    return state;
                string phase = AccessTools.DeclaredField(transitions, PhaseField).GetValue(instance).ToString();
                if (phase == IdlePhase)
                    return state;
                state.Marks = true;
                state.Lines = phase != LoadingPhase && phase != RevealPhase;
                state.By = Tag;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "map-hold-threw", "reading whether Seamless hides the map lines threw "
                    + ex.GetType().Name + ": " + ex.Message + "; they stay on", 30.0);
            }
            return state;
        }

        /// <summary>The prefix's answer: true lets the mod decide, false has the load run now.</summary>
        internal static bool LetTheModDecide(GameScenes scene, Type transitions, ref bool result)
        {
            if (ParsekGameModeGate.CheckInert("Seamless.AllowLoadScene")) return true; // S9 game-mode gate
            string reason;
            try
            {
                if (!DecidesNow(transitions))
                    return true;
                reason = Decide(scene, RewatchHooks.CallIsRunning,
                    () => SceneExitInterceptor.s_AllowNextLoadScene
                        && SceneExitInterceptor.s_AllowNextLoadSceneDestination == scene,
                    () => RewindInvokeContext.Pending,
                    () => reloadSwitchFrame >= 0 && reloadSwitchFrame == CurrentFrame(),
                    () => SceneExitInterceptor.WouldAskBeforeExit(scene));
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "decide-threw", "deciding on a scene load threw "
                    + ex.GetType().Name + ": " + ex.Message + "; left to Seamless", 30.0);
                return true;
            }
            if (reason == null)
                return true;
            ParsekLog.Info(Tag, "Scene load goes through at once, without Seamless's camera move: dest="
                + scene + " reason=" + reason);
            result = true;
            return false;
        }

        /// <summary>
        /// A switch to a ship that is not loaded reloads the flight, as stock does it: Parsek closes
        /// the recording of the ship that is left for that reload.
        /// </summary>
        internal static bool LetTheModSwitch(bool hasTarget, bool targetLoaded, uint targetPid, ref bool result)
        {
            if (!hasTarget || targetLoaded)
                return true;
            if (ParsekGameModeGate.CheckInert("Seamless.TakeOverSwitch")) return true; // S9 game-mode gate
            reloadSwitchFrame = CurrentFrame();
            ParsekLog.Info(Tag, "Ship switch reloads the flight, as without Seamless: targetPid=" + targetPid);
            result = false;
            return false;
        }

        private static int CurrentFrame()
        {
            return FrameForTesting != null ? FrameForTesting() : UnityFrameCount();
        }

        // Kept out of its caller: outside Unity the JIT refuses a method whose body calls an ECall.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int UnityFrameCount() => Time.frameCount;

        internal static void ResetForTesting()
        {
            FrameForTesting = null;
            reloadSwitchFrame = -1;
        }
    }

    [HarmonyPatch]
    internal static class SeamlessLoadPatch
    {
        static bool Prepare(MethodBase original)
        {
            if (original != null) return true; // Harmony's second call, for the found method
            if (!Seamless.CanPatch(Seamless.AllowLoadSceneMethod,
                    "the Merge / Discard question can stand behind its picture for up to two minutes"))
                return false;
            Type transitions = AccessTools.TypeByName(Seamless.TransitionsTypeName);
            MapPictureHold.SetSource(() => Seamless.ReadMapHold(transitions));
            ParsekLog.Info(Seamless.Tag, "Seamless found: version=" + transitions.Assembly.GetName().Version);
            return true;
        }

        static MethodBase TargetMethod() => Seamless.Resolve(
            AccessTools.TypeByName(Seamless.TransitionsTypeName), Seamless.AllowLoadSceneMethod);

        static bool Prefix(MethodBase __originalMethod, GameScenes __0, ref bool __result)
            => Seamless.LetTheModDecide(__0, __originalMethod.DeclaringType, ref __result);
    }

    [HarmonyPatch]
    internal static class SeamlessSwitchPatch
    {
        static bool Prepare(MethodBase original)
        {
            return original != null || Seamless.CanPatch(Seamless.TakeOverSwitchMethod,
                "a switch to a far ship can go on with the recording of the ship that was left");
        }

        static MethodBase TargetMethod() => Seamless.Resolve(
            AccessTools.TypeByName(Seamless.TransitionsTypeName), Seamless.TakeOverSwitchMethod);

        static bool Prefix(Vessel __0, ref bool __result)
        {
            bool hasTarget = __0 != null;
            return Seamless.LetTheModSwitch(hasTarget, hasTarget && __0.loaded, hasTarget ? __0.persistentId : 0u,
                ref __result);
        }
    }
}
