using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What one <c>UiAction op=trim</c> step asks of the Route Trim window.</summary>
    internal enum UiRouteTrimIntent
    {
        /// <summary>No arg beyond the window: read the form back.</summary>
        Read = 0,

        /// <summary><c>trimRow=&lt;n&gt; trimTick=true|false</c>: set one row's box.</summary>
        Tick = 1,

        /// <summary><c>trimPress=apply|createpaused|createactivate|cancel</c>.</summary>
        Press = 2,
    }

    /// <summary>
    /// Pure half of <c>UiAction op=trim window=routetrim</c>: drive the Route Trim window
    /// (plan-route-loop-start-choice.md 2.7) the way a player does. Three forms: no arg reads
    /// the open form back; <c>trimRow= trimTick=</c> sets one row's Use box through the
    /// window's own click body (the tick rules and the preview included); <c>trimPress=</c>
    /// presses Apply, Create Paused, Create and Activate or Cancel through the window's own
    /// press body. The window is opened with <c>op=target window=routetrim</c> (<c>route=</c>
    /// for the trim form, <c>mission=</c> for a drawn candidate's create form). The applier
    /// (<c>ParsekTestCommandAddon.UiRouteTrim.cs</c>) owns every live touch; the grammar, the
    /// refusal vocabulary and the payload live here so they are xUnit-covered without KSP.
    ///
    /// <para><b>A GREYED CONTROL IS NOT PRESSED.</b> A box the window draws disabled answers
    /// REJECTED <c>row-not-tickable</c>; a greyed Apply / Create answers REJECTED
    /// <c>press-greyed</c>. ONE-PHASE: each form is decided synchronously in the window's own
    /// method, and a press closes the window in that call.</para>
    /// </summary>
    internal static class TestCommandUiRouteTrim
    {
        internal const string RowArg = "trimRow";
        internal const string TickArg = "trimTick";
        internal const string PressArg = "trimPress";

        internal const string PressApplyToken = "apply";
        internal const string PressCreatePausedToken = "createpaused";
        internal const string PressCreateActivateToken = "createactivate";
        internal const string PressCancelToken = "cancel";

        /// <summary>The closed <c>trimPress=</c> values, in the window's button order.</summary>
        internal static readonly string[] PressValues =
            { PressApplyToken, PressCreatePausedToken, PressCreateActivateToken, PressCancelToken };

        /// <summary><c>op=trim</c> named a window other than <c>routetrim</c>.</summary>
        internal const string UnsupportedWindowReason = "trim-unsupported-window";

        /// <summary><c>trimPress=</c> together with <c>trimRow=</c> / <c>trimTick=</c>.</summary>
        internal const string ArgConflictReason = "trim-arg-conflict";

        /// <summary><c>trimRow=</c> without <c>trimTick=</c>, or the other way round.</summary>
        internal const string TickArgMissingReason = "trim-tick-arg-missing";

        /// <summary><c>trimRow=</c> is not a non-negative integer.</summary>
        internal const string RowArgInvalidReason = "trim-row-invalid";

        /// <summary><c>trimTick=</c> is not <c>true</c> / <c>false</c>.</summary>
        internal const string TickArgInvalidReason = "trim-tick-invalid";

        /// <summary><c>trimPress=</c> is not one of <see cref="PressValues"/>.</summary>
        internal const string PressArgInvalidReason = "trim-press-invalid";

        /// <summary>The window is open on no target (nothing to read, tick or press).</summary>
        internal const string NotOpenReason = "routetrim-not-open";

        /// <summary>
        /// Parses the step's args into one intent. A press excludes a tick; a tick needs
        /// both its args. Pure.
        /// </summary>
        internal static bool TryParse(string rawRow, string rawTick, string rawPress,
            out UiRouteTrimIntent intent, out int row, out bool tick, out RouteTrimPress press,
            out string rejectReason)
        {
            intent = UiRouteTrimIntent.Read;
            row = -1;
            tick = false;
            press = RouteTrimPress.Cancel;
            rejectReason = null;
            bool hasRow = rawRow != null, hasTick = rawTick != null, hasPress = rawPress != null;
            if (hasPress && (hasRow || hasTick))
            {
                rejectReason = ArgConflictReason;
                return false;
            }
            if (hasPress)
            {
                if (!TryParsePress(rawPress, out press))
                {
                    rejectReason = PressArgInvalidReason;
                    return false;
                }
                intent = UiRouteTrimIntent.Press;
                return true;
            }
            if (!hasRow && !hasTick)
                return true;
            if (hasRow != hasTick)
            {
                rejectReason = TickArgMissingReason;
                return false;
            }
            if (!int.TryParse(rawRow, NumberStyles.None, CultureInfo.InvariantCulture, out row) || row < 0)
            {
                row = -1;
                rejectReason = RowArgInvalidReason;
                return false;
            }
            if (rawTick == "true") tick = true;
            else if (rawTick == "false") tick = false;
            else
            {
                rejectReason = TickArgInvalidReason;
                return false;
            }
            intent = UiRouteTrimIntent.Tick;
            return true;
        }

        /// <summary>The press a <c>trimPress=</c> token names. Pure.</summary>
        internal static bool TryParsePress(string raw, out RouteTrimPress press)
        {
            switch (raw)
            {
                case PressApplyToken: press = RouteTrimPress.Apply; return true;
                case PressCreatePausedToken: press = RouteTrimPress.CreatePaused; return true;
                case PressCreateActivateToken: press = RouteTrimPress.CreateAndActivate; return true;
                case PressCancelToken: press = RouteTrimPress.Cancel; return true;
                default: press = RouteTrimPress.Cancel; return false;
            }
        }

        /// <summary>The wire token of a press. Pure.</summary>
        internal static string PressToken(RouteTrimPress press)
        {
            switch (press)
            {
                case RouteTrimPress.Apply: return PressApplyToken;
                case RouteTrimPress.CreatePaused: return PressCreatePausedToken;
                case RouteTrimPress.CreateAndActivate: return PressCreateActivateToken;
                default: return PressCancelToken;
            }
        }

        /// <summary>The wire token of a form mode. Pure.</summary>
        internal static string ModeToken(RouteTrimWindowMode mode)
        {
            switch (mode)
            {
                case RouteTrimWindowMode.Trim: return "trim";
                case RouteTrimWindowMode.Create: return "create";
                default: return "none";
            }
        }

        /// <summary>
        /// OK payload: <c>op=trim window=routetrim action=read|tick|&lt;press&gt; mode=
        /// target= rows= ticks= tickable= confirm= open=</c>. <c>ticks</c> and
        /// <c>tickable</c> are one <c>1</c> / <c>0</c> per row in row order (<c>-</c> for no
        /// rows); <c>confirm</c> is whether Apply / Create would be pressed. Pure.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildPayload(string action,
            RouteTrimWindowMode mode, string target, int rows, string ticks, string tickable,
            bool confirmEnabled, bool open)
            => new List<KeyValuePair<string, string>>
            {
                Kv("op", TestCommandUiAction.TrimOpToken),
                Kv("window", TestCommandUiAction.RouteTrimWindow),
                Kv("action", action ?? string.Empty),
                Kv("mode", ModeToken(mode)),
                Kv("target", string.IsNullOrEmpty(target) ? "-" : target),
                Kv("rows", rows.ToString(CultureInfo.InvariantCulture)),
                Kv("ticks", string.IsNullOrEmpty(ticks) ? "-" : ticks),
                Kv("tickable", string.IsNullOrEmpty(tickable) ? "-" : tickable),
                Kv("confirm", confirmEnabled ? "true" : "false"),
                Kv("open", open ? "true" : "false"),
            };

        private static KeyValuePair<string, string> Kv(string k, string v)
            => new KeyValuePair<string, string>(k, v);
    }
}
