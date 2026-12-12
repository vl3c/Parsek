namespace Parsek.TestCommands
{
    /// <summary>
    /// GUI-seam partial: the applier for <c>UiAction op=trim window=routetrim</c>. Every
    /// form runs the Route Trim window's OWN method: a tick goes through
    /// <c>RouteTrimWindowUI.TryTickRowForTesting</c> (the click body: the tick rules, the
    /// preview), a press through <c>RouteTrimWindowUI.Press</c> (the drawn buttons' press
    /// body: the greyed check, the rewatch lock, the trim apply or the Logistics create
    /// path). No synthesised input. Pure half: <see cref="TestCommandUiRouteTrim"/>.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void UiActionTrimOp(ParsedCommand cmd, ParsekUI ui, UiWindowSpec spec)
        {
            if (spec.Name != TestCommandUiAction.RouteTrimWindow)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiRouteTrim.UnsupportedWindowReason + $" window={spec.Name}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiRouteTrim.UnsupportedWindowReason} window={spec.Name} "
                    + $"valid={TestCommandUiAction.RouteTrimWindow}");
                return;
            }
            if (!TestCommandUiRouteTrim.TryParse(
                    ArgOrNull(cmd, TestCommandUiRouteTrim.RowArg),
                    ArgOrNull(cmd, TestCommandUiRouteTrim.TickArg),
                    ArgOrNull(cmd, TestCommandUiRouteTrim.PressArg),
                    out UiRouteTrimIntent intent, out int row, out bool tick,
                    out RouteTrimPress press, out string reject))
            {
                ParsekLog.Warn(Tag, $"uiaction rejected reason={reject} window={spec.Name}");
                SetExecResult("REJECTED", null, $"{reject} window={spec.Name}");
                return;
            }

            RouteTrimWindowUI window = ParsekWindowSet.Of(ui).GetRouteTrimUI();
            if (window == null || window.ModeForTesting == RouteTrimWindowMode.None)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiRouteTrim.NotOpenReason + $" window={spec.Name}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiRouteTrim.NotOpenReason} window={spec.Name} "
                    + "(open a form first: op=target window=routetrim route= or mission=)");
                return;
            }

            // Read before a press closes the window, so the payload names the form pressed.
            RouteTrimWindowMode mode = window.ModeForTesting;
            string target = window.TargetIdForTesting;
            string action;
            string refusal = null;
            switch (intent)
            {
                case UiRouteTrimIntent.Tick:
                    action = "tick";
                    window.TryTickRowForTesting(row, tick, out refusal);
                    break;
                case UiRouteTrimIntent.Press:
                    action = TestCommandUiRouteTrim.PressToken(press);
                    window.Press(press, out refusal);
                    break;
                default:
                    action = "read";
                    break;
            }

            string ticks = window.TicksTokenForTesting;
            string tickable = window.TickableTokenForTesting;
            int rows = window.RowCountForTesting;
            bool confirm = window.ConfirmEnabledForTesting;
            bool open = window.IsOpen;
            if (refusal != null)
            {
                ParsekLog.Warn(Tag, $"uiaction rejected reason={refusal} window={spec.Name} "
                    + $"action={action} mode={TestCommandUiRouteTrim.ModeToken(mode)} target={target ?? "-"} "
                    + $"ticks={ticks} confirmReason={window.ConfirmReasonForTesting ?? "-"} "
                    + $"result={window.ResultLineForTesting ?? "-"}");
                SetExecResult("REJECTED", null,
                    $"{refusal} window={spec.Name} action={action} ticks={ticks}");
                return;
            }

            ParsekLog.Info(Tag, $"uiaction trim window={spec.Name} action={action} "
                + $"mode={TestCommandUiRouteTrim.ModeToken(mode)} target={target ?? "-"} rows={Int(rows)} "
                + $"ticks={ticks} tickable={tickable} confirm={Bool(confirm)} open={Bool(open)} "
                + $"choice=[{window.ChoiceForTesting ?? "-"}] title='{window.TitleForTesting}' "
                + $"now='{window.NowLineForTesting ?? "-"}' result='{window.ResultLineForTesting ?? "-"}' "
                + $"warning='{window.WarningLineForTesting ?? "-"}'");
            SetExecResult("OK",
                TestCommandUiRouteTrim.BuildPayload(action, mode, target, rows, ticks, tickable, confirm, open),
                null);
        }
    }
}
