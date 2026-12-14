using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the automation-only <c>MenusKey</c> verb; the contract and
    /// every decision are on <see cref="TestCommandMenusKey"/>.
    ///
    /// <para><b>press</b> posts WM_KEYDOWN to KSP's own window (<see cref="MenusKeyNative"/>),
    /// then polls Unity's input each Update until the key reads held, posts WM_KEYUP and polls
    /// until it reads released. The key travels the player's path: Unity's input, the host's
    /// <c>KeyBinding.GetKeyDown</c> read and its skip rules, and every stock reader of the same
    /// key. A key posted down is always posted up again: by the poll, and by
    /// <see cref="ResetMenusKeyState"/> when the command ends any other way.</para>
    ///
    /// <para><b>bind</b> writes <see cref="ParsekKeyBindings.TOGGLE_MENUS"/> (the field stock's
    /// Settings row writes) and calls stock's <c>GameSettings.SaveSettings</c>, whose Parsek
    /// postfix stores the key, as stock's Settings Apply does.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private IntPtr menusKeyWindow;
        private KeyCode menusKeyCode;
        private ushort menusKeyVk;
        private uint menusKeyScan;
        private MenusKeyPressPhase menusKeyPhase;
        private bool menusKeySeen;
        private bool menusKeyDownPosted;
        private int menusKeyDownFrames;
        private int menusKeyUpFrames;
        private string menusKeyScene;

        private void MenusKeyImpl(ParsedCommand cmd)
        {
            string opArg = ArgOrNull(cmd, TestCommandMenusKey.OpKey);
            string opReason = TestCommandMenusKey.ParseOp(opArg, out MenusKeyOp op);
            if (opReason != null)
            {
                RejectMenusKey(opReason, "op=" + (opArg ?? string.Empty));
                return;
            }
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            string sceneReason = TestCommandMenusKey.DecideScene(op, scene);
            if (sceneReason != null)
            {
                RejectMenusKey(sceneReason, "op=" + opArg + " scene=" + HighLogic.LoadedScene);
                return;
            }
            switch (op)
            {
                case MenusKeyOp.Press: MenusKeyPress(cmd, scene); return;
                case MenusKeyOp.Bind: MenusKeyBind(cmd); return;
                default: MenusKeyStatus(scene); return;
            }
        }

        private void MenusKeyPress(ParsedCommand cmd, TestCommandScene scene)
        {
            string keyArg = ArgOrNull(cmd, TestCommandMenusKey.KeyKey);
            string argReason = TestCommandMenusKey.ParsePressArgs(keyArg, out KeyCode code, out ushort vk);
            if (argReason != null)
            {
                RejectMenusKey(argReason, "key=" + (keyArg ?? string.Empty));
                return;
            }
            if (!OwnProcessWindowFinder.IsWindowsHost())
            {
                RejectMenusKey(TestCommandMenusKey.NotWindowsReason, "os=" + Environment.OSVersion.Platform);
                return;
            }
            IntPtr hwnd = OwnProcessWindowFinder.FindOwnWindow(out bool visible);
            if (hwnd == IntPtr.Zero)
            {
                RejectMenusKey(TestCommandMenusKey.WindowNotFoundReason, "key=" + keyArg);
                return;
            }
            uint scan = MenusKeyNative.ScanCodeFor(vk);
            if (!MenusKeyNative.PostKey(hwnd, vk, scan, keyUp: false))
            {
                ParsekLog.Error(Tag, "menuskey error reason=" + TestCommandMenusKey.PostFailedReason
                    + " key=" + keyArg + " vk=" + vk + " visible=" + visible);
                SetExecResult("ERROR", null, TestCommandMenusKey.PostFailedReason);
                return;
            }
            menusKeyWindow = hwnd;
            menusKeyCode = code;
            menusKeyVk = vk;
            menusKeyScan = scan;
            menusKeyPhase = MenusKeyPressPhase.AwaitDown;
            menusKeySeen = false;
            menusKeyDownPosted = true;
            menusKeyDownFrames = 0;
            menusKeyUpFrames = 0;
            menusKeyScene = TestCommandUiAction.SceneToken(scene);
            ParsekLog.Verbose(Tag, "menuskey key down posted key=" + keyArg + " vk=" + vk
                + " scan=" + scan + " visible=" + visible);
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteMenusKey(double now)
        {
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now,
                DeferralBudget.BudgetSeconds(TestCommandMenusKey.Verb));
            bool held = ReadMenusKeyHeld(menusKeyCode);
            int frames = menusKeyPhase == MenusKeyPressPhase.AwaitDown ? menusKeyDownFrames : menusKeyUpFrames;
            MenusKeyPollAction action = TestCommandMenusKey.DecidePoll(menusKeyPhase, held, menusKeySeen,
                frames, expired);
            switch (action)
            {
                case MenusKeyPollAction.NotYet:
                    if (menusKeyPhase == MenusKeyPressPhase.AwaitDown) menusKeyDownFrames++;
                    else menusKeyUpFrames++;
                    return;
                case MenusKeyPollAction.ReleaseKey:
                    menusKeySeen = held;
                    menusKeyPhase = MenusKeyPressPhase.AwaitUp;
                    PostMenusKeyUp();
                    return;
                case MenusKeyPollAction.Ok:
                    FinishMenusKeyPress("OK", null);
                    return;
                case MenusKeyPollAction.NotSeen:
                    FinishMenusKeyPress("ERROR", TestCommandMenusKey.KeyNotSeenReason);
                    return;
                default:
                    FinishMenusKeyPress("ERROR", TestCommandMenusKey.KeyNotReleasedReason);
                    return;
            }
        }

        private void FinishMenusKeyPress(string verdict, string reason)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string key = menusKeyCode.ToString();
            ushort vk = menusKeyVk;
            bool seen = menusKeySeen;
            int downFrames = menusKeyDownFrames;
            int upFrames = menusKeyUpFrames;
            string scene = menusKeyScene;
            ClearTwoPhase();
            bool shown = ReadHostShowUi();
            string binding = ParsekKeyBindings.Describe(ParsekKeyBindings.Current);
            bool ok = verdict == "OK";
            string line = TestCommandMenusKey.FormatPressLine(key, seen, downFrames, shown, scene,
                ReadMenusKeyMapView(), binding, reason);
            if (ok)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict,
                ok ? TestCommandMenusKey.BuildPressPayload(key, vk, downFrames, upFrames, shown, binding, scene)
                   : null,
                ok ? null : reason, dequeueHead: true);
        }

        private void PostMenusKeyUp()
        {
            if (!menusKeyDownPosted) return;
            menusKeyDownPosted = false;
            if (!MenusKeyNative.PostKey(menusKeyWindow, menusKeyVk, menusKeyScan, keyUp: true))
                ParsekLog.Warn(Tag, "menuskey key up not posted key=" + menusKeyCode + " vk=" + menusKeyVk);
        }

        /// <summary>A key posted down never outlives its command (a completion throw or a
        /// timeout clears the two-phase state through <c>ClearTwoPhase</c>).</summary>
        private void ResetMenusKeyState()
        {
            PostMenusKeyUp();
            menusKeyWindow = IntPtr.Zero;
            menusKeyCode = KeyCode.None;
            menusKeyVk = 0;
            menusKeyScan = 0;
            menusKeyPhase = MenusKeyPressPhase.AwaitDown;
            menusKeySeen = false;
            menusKeyDownFrames = 0;
            menusKeyUpFrames = 0;
            menusKeyScene = null;
        }

        private void MenusKeyBind(ParsedCommand cmd)
        {
            string primaryArg = ArgOrNull(cmd, TestCommandMenusKey.PrimaryKey);
            string secondaryArg = ArgOrNull(cmd, TestCommandMenusKey.SecondaryKey);
            string argReason = TestCommandMenusKey.ParseBindArgs(primaryArg, secondaryArg,
                out KeyCode primary, out KeyCode secondary);
            if (argReason != null)
            {
                RejectMenusKey(argReason, "primary=" + (primaryArg ?? string.Empty)
                    + " secondary=" + (secondaryArg ?? string.Empty));
                return;
            }
            ParsekKeyBindings.EnsureLoaded();
            KeyBinding binding = ParsekKeyBindings.CreateDefault();
            binding.primary = new KeyCodeExtended(primary);
            binding.secondary = new KeyCodeExtended(secondary);
            ParsekKeyBindings.TOGGLE_MENUS = binding;
            // Stock's own save, as Settings Apply makes it: the Parsek postfix stores the key.
            GameSettings.SaveSettings();
            string described = ParsekKeyBindings.Describe(binding);
            string stored = ReadStoredMenusKey();
            ParsekLog.Info(Tag, TestCommandMenusKey.FormatBindLine(described, stored));
            SetExecResult("OK", TestCommandMenusKey.BuildBindPayload(described, stored), null);
        }

        private void MenusKeyStatus(TestCommandScene scene)
        {
            string described = ParsekKeyBindings.Describe(ParsekKeyBindings.Current);
            bool shown = ReadHostShowUi();
            string sceneToken = TestCommandUiAction.SceneToken(scene);
            string stored = ReadStoredMenusKey();
            ParsekLog.Info(Tag, TestCommandMenusKey.FormatStatusLine(described, shown, sceneToken, stored));
            SetExecResult("OK", TestCommandMenusKey.BuildStatusPayload(described, shown, sceneToken, stored), null);
        }

        private static string ReadStoredMenusKey()
            => ParsekSettingsPersistence.TryGetStoredToggleMenusKey(out string primary, out string secondary)
                ? TestCommandMenusKey.FormatKeyPair(primary, secondary)
                : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMenusKeyHeld(KeyCode code) => Input.GetKeyDown(code) || Input.GetKey(code);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMenusKeyMapView()
        {
            try { return HighLogic.LoadedScene == GameScenes.FLIGHT && MapView.MapIsEnabled; }
            catch (Exception) { return false; }
        }

        private void RejectMenusKey(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "menuskey rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
