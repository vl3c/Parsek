using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>The three ops of <c>MenusKey</c>.</summary>
    internal enum MenusKeyOp
    {
        None = 0,
        Press,
        Bind,
        Status,
    }

    /// <summary>Where a pending <c>MenusKey op=press</c> stands.</summary>
    internal enum MenusKeyPressPhase
    {
        /// <summary>WM_KEYDOWN posted; waiting for Unity's input to report the key held.</summary>
        AwaitDown = 0,
        /// <summary>WM_KEYUP posted; waiting for Unity's input to report the key released.</summary>
        AwaitUp,
    }

    /// <summary>What one poll of a pending <c>MenusKey op=press</c> does.</summary>
    internal enum MenusKeyPollAction
    {
        NotYet = 0,
        /// <summary>Post WM_KEYUP now (the key was seen, or the down wait ran out).</summary>
        ReleaseKey,
        Ok,
        NotSeen,
        NotReleased,
    }

    /// <summary>
    /// Pure half of the automation-only <c>MenusKey</c> verb (lanes KEY-1 / KEY-2, todo
    /// PARSEK-MENUS-KEY): the Parsek menus key (<see cref="ParsekKeyBindings.TOGGLE_MENUS"/>)
    /// pressed as a player presses it, rebound as stock's Settings Apply rebinds it, and read.
    ///
    /// <para><b>Why a real key.</b> Every other seam verb that stands for a key press runs the
    /// code behind the key read (<c>CycleVessel</c>), so the read itself is never exercised.
    /// The menus key's whole contract is the read: <c>KeyBinding.GetKeyDown</c> in the flight
    /// and Space Center hosts, the skip rules (text field, pause menu, F2, an EVA kerbal and
    /// stock's parachute key) and stock's own reader of the same key. So <c>op=press</c>
    /// posts <c>WM_KEYDOWN</c> / <c>WM_KEYUP</c> to KSP's own window (found by pid,
    /// <see cref="OwnProcessWindowFinder"/>), which Unity's input reads like a keyboard,
    /// without taking the focus. Windows only.</para>
    ///
    /// <para><b>Grammar.</b> <c>cmd=MenusKey op=press key=&lt;KeyCode&gt;</c> (A-Z,
    /// Alpha0-Alpha9, F1-F12, Comma, Period, Slash); <c>op=bind primary=&lt;KeyCode&gt; [secondary=&lt;KeyCode|None&gt;]</c>;
    /// <c>op=status</c>. <c>press</c> and <c>status</c> run in FLIGHT (map view included) and
    /// at the Space Center, the scenes whose host reads the key; <c>bind</c> in any scene with
    /// a loaded game.</para>
    ///
    /// <para><b>press</b>, TWO-PHASE on the default budget: WM_KEYDOWN, then each poll reads
    /// <c>Input.GetKeyDown || Input.GetKey</c>; once seen (or after
    /// <see cref="DownFrameLimit"/> polls) WM_KEYUP, then the polls wait for the key to read
    /// released (at most <see cref="UpFrameLimit"/>). OK <c>op=press key= vk= seen=true frames=
    /// releaseFrames= menus=open|closed binding= scene=</c>; ERROR
    /// <c>menuskey-key-not-seen</c> when Unity never read the key (a lane then reds plainly
    /// instead of reading a skipped press), <c>menuskey-key-not-released</c> when it never read
    /// the release. Line <c>menuskey press key= seen= frames= menus= scene=</c>.</para>
    ///
    /// <para><b>bind</b>, SINGLE-PHASE: writes the binding into
    /// <see cref="ParsekKeyBindings.TOGGLE_MENUS"/> (the field stock's Settings row writes) and
    /// calls <c>GameSettings.SaveSettings</c>, whose Parsek postfix stores it
    /// (<c>Parsek menus key saved:</c>). OK <c>op=bind key= stored=</c>; line
    /// <c>menuskey bind key= stored=</c>.</para>
    ///
    /// <para><b>status</b>, SINGLE-PHASE, read-only: OK <c>op=status key= menus= scene=
    /// stored=</c>; line <c>menuskey status key= menus= scene= stored=</c>.</para>
    /// </summary>
    internal static class TestCommandMenusKey
    {
        internal const string Verb = "MenusKey";
        internal const string OpKey = "op";
        internal const string KeyKey = "key";
        internal const string PrimaryKey = "primary";
        internal const string SecondaryKey = "secondary";
        internal const string PressOp = "press";
        internal const string BindOp = "bind";
        internal const string StatusOp = "status";

        /// <summary>Polls the press waits for Unity to read the key down before it releases it
        /// and answers <see cref="KeyNotSeenReason"/>.</summary>
        internal const int DownFrameLimit = 120;

        /// <summary>Polls the press waits for Unity to read the key released after WM_KEYUP.</summary>
        internal const int UpFrameLimit = 120;

        internal const string OpArgMissingReason = "menuskey-op-arg-missing";
        internal const string OpArgInvalidReason = "menuskey-op-arg-invalid";
        internal const string KeyArgMissingReason = "menuskey-key-arg-missing";
        internal const string KeyArgInvalidReason = "menuskey-key-arg-invalid";
        internal const string PrimaryArgMissingReason = "menuskey-primary-arg-missing";
        internal const string PrimaryArgInvalidReason = "menuskey-primary-arg-invalid";
        internal const string SecondaryArgInvalidReason = "menuskey-secondary-arg-invalid";
        internal const string WrongSceneReason = "menuskey-wrong-scene";
        internal const string NotWindowsReason = "menuskey-not-windows";
        internal const string WindowNotFoundReason = "menuskey-window-not-found";
        internal const string PostFailedReason = "menuskey-post-failed";

        // Literal, in order: hlib's MENUSKEY_REASONS mirrors this array (MenusKeySourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "menuskey-op-arg-missing", "menuskey-op-arg-invalid",
            "menuskey-key-arg-missing", "menuskey-key-arg-invalid",
            "menuskey-primary-arg-missing", "menuskey-primary-arg-invalid",
            "menuskey-secondary-arg-invalid", "menuskey-wrong-scene",
            "menuskey-not-windows", "menuskey-window-not-found",
            "menuskey-post-failed",
        };

        internal const string KeyNotSeenReason = "menuskey-key-not-seen";
        internal const string KeyNotReleasedReason = "menuskey-key-not-released";

        // Literal, in order: hlib's MENUSKEY_ERROR_REASONS mirrors this array.
        internal static readonly string[] ErrorReasons =
        {
            "menuskey-key-not-seen", "menuskey-key-not-released",
        };

        /// <summary>Parses <c>op=</c>; null on success or the refusal reason.</summary>
        internal static string ParseOp(string raw, out MenusKeyOp op)
        {
            op = MenusKeyOp.None;
            if (string.IsNullOrEmpty(raw)) return OpArgMissingReason;
            switch (raw)
            {
                case PressOp: op = MenusKeyOp.Press; return null;
                case BindOp: op = MenusKeyOp.Bind; return null;
                case StatusOp: op = MenusKeyOp.Status; return null;
                default: return OpArgInvalidReason;
            }
        }

        /// <summary>
        /// Pure: a <see cref="KeyCode"/> member NAME, exact and case-sensitive (<c>Y</c>,
        /// <c>Alpha1</c>, <c>F5</c>). A number or a comma list, which <c>Enum.TryParse</c> would
        /// accept, is refused.
        /// </summary>
        internal static bool TryParseKeyCodeName(string raw, out KeyCode code)
        {
            code = KeyCode.None;
            if (string.IsNullOrEmpty(raw) || !char.IsLetter(raw[0])) return false;
            if (!Enum.IsDefined(typeof(KeyCode), raw)) return false;
            code = (KeyCode)Enum.Parse(typeof(KeyCode), raw);
            return true;
        }

        /// <summary>
        /// Pure: the Windows virtual-key code of a key <c>op=press</c> can post: A-Z
        /// (VK 0x41-0x5A), Alpha0-Alpha9 (0x30-0x39), F1-F12 (0x70-0x7B) and stock's warp keys Comma,
        /// Period and Slash (VK_OEM_COMMA, VK_OEM_PERIOD, VK_OEM_2). False otherwise.
        /// </summary>
        internal static bool TryMapVirtualKey(KeyCode code, out ushort vk)
        {
            int c = (int)code;
            if (c >= (int)KeyCode.A && c <= (int)KeyCode.Z)
            {
                vk = (ushort)(0x41 + (c - (int)KeyCode.A));
                return true;
            }
            if (c >= (int)KeyCode.Alpha0 && c <= (int)KeyCode.Alpha9)
            {
                vk = (ushort)(0x30 + (c - (int)KeyCode.Alpha0));
                return true;
            }
            if (c >= (int)KeyCode.F1 && c <= (int)KeyCode.F12)
            {
                vk = (ushort)(0x70 + (c - (int)KeyCode.F1));
                return true;
            }
            switch (code)
            {
                case KeyCode.Comma: vk = 0xBC; return true;
                case KeyCode.Period: vk = 0xBE; return true;
                case KeyCode.Slash: vk = 0xBF; return true;
            }
            vk = 0;
            return false;
        }

        /// <summary>Parses <c>op=press</c>'s <c>key=</c>; null on success or the refusal reason.</summary>
        internal static string ParsePressArgs(string rawKey, out KeyCode code, out ushort vk)
        {
            code = KeyCode.None;
            vk = 0;
            if (string.IsNullOrEmpty(rawKey)) return KeyArgMissingReason;
            if (!TryParseKeyCodeName(rawKey, out code) || !TryMapVirtualKey(code, out vk))
            {
                code = KeyCode.None;
                vk = 0;
                return KeyArgInvalidReason;
            }
            return null;
        }

        /// <summary>
        /// Parses <c>op=bind</c>'s <c>primary=</c> (any <see cref="KeyCode"/> name but
        /// <c>None</c>) and <c>secondary=</c> (any name, <c>None</c> included; absent is
        /// <c>None</c>); null on success or the refusal reason.
        /// </summary>
        internal static string ParseBindArgs(string rawPrimary, string rawSecondary,
            out KeyCode primary, out KeyCode secondary)
        {
            primary = KeyCode.None;
            secondary = KeyCode.None;
            if (string.IsNullOrEmpty(rawPrimary)) return PrimaryArgMissingReason;
            if (!TryParseKeyCodeName(rawPrimary, out KeyCode p) || p == KeyCode.None)
                return PrimaryArgInvalidReason;
            KeyCode s = KeyCode.None;
            if (rawSecondary != null && !TryParseKeyCodeName(rawSecondary, out s))
                return SecondaryArgInvalidReason;
            primary = p;
            secondary = s;
            return null;
        }

        /// <summary>
        /// Pure: <c>press</c> and <c>status</c> run only where a host reads the key (FLIGHT,
        /// map view included, and the Space Center); <c>bind</c> anywhere. Null or
        /// <see cref="WrongSceneReason"/>.
        /// </summary>
        internal static string DecideScene(MenusKeyOp op, TestCommandScene scene)
        {
            if (op == MenusKeyOp.Bind) return null;
            return scene == TestCommandScene.Flight || scene == TestCommandScene.SpaceCenter
                ? null
                : WrongSceneReason;
        }

        /// <summary>
        /// Pure: the <c>lParam</c> of a posted WM_KEYDOWN / WM_KEYUP: repeat count 1, the scan
        /// code in bits 16-23, not extended, no context; a key-up also sets the previous-state
        /// (30) and transition (31) bits.
        /// </summary>
        internal static uint BuildKeyLParam(uint scanCode, bool keyUp)
        {
            uint l = 1u | ((scanCode & 0xFFu) << 16);
            if (keyUp) l |= 0xC0000000u;
            return l;
        }

        /// <summary>
        /// Pure: what one poll of a pending press does. <paramref name="keyHeld"/> is Unity's
        /// read this frame (<c>GetKeyDown || GetKey</c>), <paramref name="seen"/> whether the down
        /// phase saw it, <paramref name="framesInPhase"/> the polls so far in this phase.
        /// The down phase always ends in <see cref="MenusKeyPollAction.ReleaseKey"/>, so a key
        /// posted down is always posted up again, seen or not.
        /// </summary>
        internal static MenusKeyPollAction DecidePoll(MenusKeyPressPhase phase, bool keyHeld, bool seen,
            int framesInPhase, bool expired)
        {
            if (phase == MenusKeyPressPhase.AwaitDown)
            {
                if (keyHeld || framesInPhase >= DownFrameLimit || expired)
                    return MenusKeyPollAction.ReleaseKey;
                return MenusKeyPollAction.NotYet;
            }
            if (!keyHeld)
                return seen ? MenusKeyPollAction.Ok : MenusKeyPollAction.NotSeen;
            if (framesInPhase >= UpFrameLimit || expired)
                return seen ? MenusKeyPollAction.NotReleased : MenusKeyPollAction.NotSeen;
            return MenusKeyPollAction.NotYet;
        }

        internal static string MenusToken(bool shown) => shown ? "open" : "closed";

        internal static string FormatKeyPair(string primary, string secondary)
            => (string.IsNullOrEmpty(primary) ? "None" : primary) + "/"
               + (string.IsNullOrEmpty(secondary) ? "None" : secondary);

        /// <summary>The press line, logged at the terminal (Info on OK, Error otherwise).</summary>
        internal static string FormatPressLine(string key, bool seen, int frames, bool shown, string scene,
            bool mapView, string binding, string reason)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "menuskey press key=" + (key ?? string.Empty)
                + " seen=" + (seen ? "true" : "false")
                + " frames=" + frames.ToString(ic)
                + " menus=" + MenusToken(shown)
                + " scene=" + (scene ?? string.Empty)
                + " map=" + (mapView ? "true" : "false")
                + " binding=" + (binding ?? string.Empty)
                + (reason != null ? " reason=" + reason : string.Empty);
        }

        internal static string FormatBindLine(string binding, string stored)
            => "menuskey bind key=" + (binding ?? string.Empty) + " stored=" + (stored ?? "-");

        internal static string FormatStatusLine(string binding, bool shown, string scene, string stored)
            => "menuskey status key=" + (binding ?? string.Empty)
               + " menus=" + MenusToken(shown)
               + " scene=" + (scene ?? string.Empty)
               + " stored=" + (stored ?? "-");

        /// <summary>The OK payload of <c>op=press</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildPressPayload(string key, ushort vk, int frames,
            int releaseFrames, bool shown, string binding, string scene)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", PressOp),
                new KeyValuePair<string, string>("key", key ?? string.Empty),
                new KeyValuePair<string, string>("vk", ((int)vk).ToString(ic)),
                new KeyValuePair<string, string>("seen", "true"),
                new KeyValuePair<string, string>("frames", frames.ToString(ic)),
                new KeyValuePair<string, string>("releaseFrames", releaseFrames.ToString(ic)),
                new KeyValuePair<string, string>("menus", MenusToken(shown)),
                new KeyValuePair<string, string>("binding", binding ?? string.Empty),
                new KeyValuePair<string, string>("scene", scene ?? string.Empty),
            };
        }

        /// <summary>The OK payload of <c>op=bind</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildBindPayload(string binding, string stored)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", BindOp),
                new KeyValuePair<string, string>("key", binding ?? string.Empty),
                new KeyValuePair<string, string>("stored", stored ?? "-"),
            };

        /// <summary>The OK payload of <c>op=status</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildStatusPayload(string binding, bool shown,
            string scene, string stored)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", StatusOp),
                new KeyValuePair<string, string>("key", binding ?? string.Empty),
                new KeyValuePair<string, string>("menus", MenusToken(shown)),
                new KeyValuePair<string, string>("scene", scene ?? string.Empty),
                new KeyValuePair<string, string>("stored", stored ?? "-"),
            };
    }
}
