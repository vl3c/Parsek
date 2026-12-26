using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSP.UI.Screens.DebugToolbar.Screens.Contract;
using KSP.UI.Screens.DebugToolbar.Screens.GamePlay;
using KSP.UI.Screens.DebugToolbar.Screens.Physics;
using KSP.UI.Screens.DebugToolbar.Screens.Resources;

namespace Parsek.Patches
{
    /// <summary>
    /// Tells <see cref="DebugActions"/> of each press of a button or command of the Alt+F12 debug menu that marks a
    /// race flight (plan R3E-09). Every one is a hook on the control's own handler, as spike S9 found them
    /// (2026-12-23, KSP 1.12.5): each runs once per press and never in ordinary play, while what they call does.
    /// The ten comet buttons and the kill button are here on the decompile's word: no press of them was ever seen.
    ///
    /// <para>A multiplayer game that keeps the cheats off refuses the press (<see cref="ParsekRaceCheatHold"/>), and a
    /// refused one marks nothing.</para>
    ///
    /// <para>Not here: the funds, science and reputation buttons and commands (their ledger rows say it), the
    /// cheat switches (<see cref="CheatOptionsWatch"/>), hack gravity (refused) and the teleports (they lead into the
    /// teleport test mode).</para>
    /// </summary>
    [HarmonyPatch]
    internal static class DebugActionPressPatch
    {
        internal const string ContractLeft = "contract-left", ContractRight = "contract-right";

        /// <summary>What the prefix saw; null while there is nothing to mark.</summary>
        internal sealed class Press
        {
            internal string Action;
            internal Contracts.Contract Contract;
            internal Contracts.Contract.State StateBefore;
        }

        private static Dictionary<MethodBase, string> actions;

        /// <summary>Type, handler and the action's name. The handler is the only declared method of that name.</summary>
        internal static readonly KeyValuePair<Type, string[]>[] Handlers =
        {
            On(typeof(CheatsCareer), "OnMaxTechClick", DebugActions.MaxTech, "OnMaxFacilityClick", DebugActions.MaxFacilities,
                "OnMaxXPClick", DebugActions.MaxExperience, "FixRepairableParts", DebugActions.Repair),
            On(typeof(MaxProgression), "OnPointerClick", DebugActions.MaxProgression),
            On(typeof(ConsoleCommands), "OnBadassCommand", DebugActions.ConsoleAll),
            On(typeof(ScreenContractExistingItem), "OnLeftButtonClicked", ContractLeft, "OnRightButtonClicked", ContractRight),
            On(typeof(ScreenContractNewItem), "GenerateContract", "contract-generate"),
            On(typeof(ScreenContractTools), "OnResetWeightsClicked", "contract-reset-weights", "OnRegenerateCurrentClicked", "contract-regenerate",
                "OnClearCurrentClicked", "contract-clear-current", "OnClearFinishedClicked", "contract-clear-finished"),
            On(typeof(ScreenKerbalCreate), "OnSubmitClicked", DebugActions.CreateKerbal),
            On(typeof(ScreenPhysics), "OnLoadClicked", DebugActions.PhysicsLoad),
            On(typeof(CheatsComets), "OnKillClick", "comet-kill", "OnRandomClick", "comet-random", "OnShortClick", "comet-short",
                "OnMidClick", "comet-mid", "OnLongClick", "comet-long", "OnInterstellarClick", "comet-interstellar",
                "OnSentinelClick", "comet-sentinel", "OnSentinelShortClick", "comet-sentinel-short", "OnSentinelMidClick", "comet-sentinel-mid",
                "OnSentinelLongClick", "comet-sentinel-long", "OnSentinelInterstellarClick", "comet-sentinel-interstellar"),
        };

        internal static KeyValuePair<Type, string[]> On(Type type, params string[] handlersAndActions)
        {
            return new KeyValuePair<Type, string[]>(type, handlersAndActions);
        }

        internal static Dictionary<MethodBase, string> Resolve(IEnumerable<KeyValuePair<Type, string[]>> pages, List<string> missing)
        {
            var found = new Dictionary<MethodBase, string>();
            foreach (KeyValuePair<Type, string[]> page in pages)
            {
                for (int i = 0; i < page.Value.Length; i += 2)
                {
                    MethodInfo[] named = Array.FindAll(page.Key.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly), m => m.Name == page.Value[i]);
                    if (named.Length == 1)
                        found.Add(named[0], page.Value[i + 1]);
                    else
                        missing.Add(page.Key.Name + "." + page.Value[i]);
                }
            }
            return found;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            actions = Resolve(Handlers, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(FactCapture.Tag, "Debug menu handlers not found, so a press of them marks nothing: " + string.Join(",", missing));
            return actions.Keys;
        }

        // Before every other prefix: the Comet Kill one does the work itself and keeps stock's from running.
        [HarmonyPriority(Priority.First)]
        static void Prefix(MethodBase __originalMethod, object __instance, out Press __state)
        {
            __state = null;
            string action;
            // Harmony runs this for a refused press too.
            if (!FactCapture.Armed || ParsekRaceCheatHold.Applies || actions == null || !actions.TryGetValue(__originalMethod, out action)
                || ParsekGameModeGate.CheckInert("DebugActionPressPatch.Prefix")) // S9 game-mode gate
                return;
            var press = new Press { Action = action };
            try
            {
                if (!CanAct(action))
                    return;
                if (action == ContractLeft || action == ContractRight)
                {
                    press.Contract = ReadContract(__instance);
                    if (press.Contract == null)
                        return;
                    press.StateBefore = press.Contract.ContractState;
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(FactCapture.Tag, "Debug action not read before it ran: action=" + action + " " + ex.GetType().Name + ": " + ex.Message);
            }
            __state = press;
            DebugActions.Enter(action);
        }

        static Exception Finalizer(Exception __exception, Press __state)
        {
            if (__state != null)
                DebugActions.Exit(MarkOf(__state), ReadClock());
            return __exception;
        }

        private static string MarkOf(Press press)
        {
            return press.Contract == null ? press.Action
                : ContractMark(press.Action == ContractLeft, press.StateBefore, press.Contract.ContractState);
        }

        /// <summary>
        /// Pure: what a press on a contract's line did, null when nothing (Parsek refuses some). Decompiled
        /// <c>ScreenContractExistingItem</c>: the left button completes an active contract and accepts an offered one;
        /// the right one cancels an active one, declines an offered one and takes any other off the list.
        /// </summary>
        internal static string ContractMark(bool left, Contracts.Contract.State before, Contracts.Contract.State after)
        {
            bool active = before == Contracts.Contract.State.Active, offered = before == Contracts.Contract.State.Offered;
            if (!active && !offered)
                return left ? null : "contract-remove";
            if (before == after)
                return null;
            return left ? active ? "contract-complete" : "contract-accept" : active ? "contract-cancel" : "contract-decline";
        }

        // Stock's own first test of each (decompiled): without the module, which a sandbox game lacks, a press does nothing.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CanAct(string action)
        {
            switch (action)
            {
                case DebugActions.MaxTech: return ResearchAndDevelopment.Instance != null;
                case DebugActions.MaxFacilities: return ScenarioUpgradeableFacilities.Instance != null;
                case DebugActions.MaxProgression: return ProgressTracking.Instance != null;
                default: return true;
            }
        }

        private static readonly MethodInfo ContractOfRow = AccessTools.PropertyGetter(typeof(ScreenContractExistingItem), "contract");

        private static Contracts.Contract ReadContract(object row)
        {
            return row != null && ContractOfRow != null ? ContractOfRow.Invoke(row, null) as Contracts.Contract : null;
        }

        /// <summary>NaN with no game loaded: the debug menu opens at the main menu too, where stock's clock throws
        /// (decompiled <c>Planetarium.GetUniversalTime</c>). No mark takes that date.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static double ReadClock()
        {
            return HighLogic.CurrentGame == null ? double.NaN : Planetarium.GetUniversalTime();
        }
    }

    /// <summary>The object thrower's switch, which is all of it that can be seen (<c>CheatsObjectThrower.OnArmedToggle</c>).</summary>
    [HarmonyPatch(typeof(CheatsObjectThrower), "OnArmedToggle")]
    internal static class DebugObjectThrowerPatch
    {
        // In every save: it stays armed through loads. A press that a multiplayer game refuses changed nothing, and
        // Harmony runs this all the same (its 2.2.1 hands a postfix no __runOriginal that says so).
        static void Postfix(bool __0)
        {
            if (!__0 || !ParsekRaceCheatHold.Applies)
                DebugActions.NoteThrower(__0, DebugActionPressPatch.ReadClock());
        }
    }

    /// <summary>The Resources page's switch for the heat of drills and converters (<c>ScreenResources.OnHeatGenerationToggle</c>).</summary>
    [HarmonyPatch(typeof(ScreenResources), "OnHeatGenerationToggle")]
    internal static class DebugHeatSwitchPatch
    {
        static void Postfix(bool __0)
        {
            if (__0 || !ParsekRaceCheatHold.Applies)
                DebugActions.NoteHeatSwitch(__0, DebugActionPressPatch.ReadClock());
        }
    }

    /// <summary>
    /// <c>ProgressNode.CheatComplete</c>, the one way a milestone is completed outside any flight. Stock calls it for
    /// a finished one too and then does nothing (decompiled): that one may have been reached honestly. No event can
    /// stand for it: Max Progression's right click fires no <c>OnProgressAchieved</c>, its left click 3614 (spike S9).
    /// </summary>
    [HarmonyPatch(typeof(ProgressNode), nameof(ProgressNode.CheatComplete))]
    internal static class DebugMilestoneCompletePatch
    {
        static void Prefix(ProgressNode __instance)
        {
            if (!FactCapture.Armed || __instance == null || __instance.IsComplete
                || ParsekGameModeGate.CheckInert("DebugMilestoneCompletePatch.Prefix")) // S9 game-mode gate
                return;
            DebugActions.NoteCompletion(GameStateRecorder.QualifyMilestoneId(__instance), RowDate(DebugActionPressPatch.ReadClock()));
        }

        /// <summary>The date of the milestone's ledger row, by which the board finds it: a row of no flight is moved
        /// just after a rewind (<see cref="LedgerHeldWindow.StampKscOriginRow"/>).</summary>
        internal static double RowDate(double ut)
        {
            // Stock's event comes after this, so it has no stamp to read yet.
            bool ofNoFlight = string.IsNullOrEmpty(GameStateRecorder.ResolveCurrentRecordingTag()) && !GameStateRecorder.HasClaimingLiveRecorder();
            return ofNoFlight ? LedgerHeldWindow.ResolveKscRowUT(ut, LedgerHeldWindow.HeldThroughUT) : ut;
        }
    }
}
