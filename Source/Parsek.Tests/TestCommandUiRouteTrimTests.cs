using System.Linq;
using Parsek;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of <c>UiAction op=trim window=routetrim</c> and of
    /// <c>op=target window=routetrim</c>: the arg grammar, the refusal vocabulary and the
    /// payload. The window's own click and press bodies are driven by the seam in game.
    /// </summary>
    public class TestCommandUiRouteTrimTests
    {
        [Fact]
        public void TrimOp_ParsesRoundTrips_NeedsItsWindowOpen_AndIsOnePhase()
        {
            Assert.True(TestCommandUiAction.TryParseOp("trim", out UiActionOp op, out string reject));
            Assert.Null(reject);
            Assert.Equal(UiActionOp.Trim, op);
            Assert.Equal("trim", TestCommandUiAction.OpToken(UiActionOp.Trim));
            Assert.True(TestCommandUiAction.OpNeedsWindow(UiActionOp.Trim));
            Assert.True(TestCommandUiAction.OpRequiresWindowOpen(UiActionOp.Trim));
            Assert.False(TestCommandUiAction.OpIsTwoPhase(UiActionOp.Trim));
        }

        [Fact]
        public void RouteTrimWindow_IsInTheTable()
        {
            Assert.True(TestCommandUiAction.TryResolveWindow(
                "routetrim", out UiWindowSpec spec, out string reason));
            Assert.Null(reason);
            Assert.Equal(TestCommandUiAction.RouteTrimWindow, spec.Name);
        }

        [Fact]
        public void NoArgs_IsARead()
        {
            Assert.True(TestCommandUiRouteTrim.TryParse(null, null, null,
                out UiRouteTrimIntent intent, out int row, out _, out _, out string reject));
            Assert.Equal(UiRouteTrimIntent.Read, intent);
            Assert.Equal(-1, row);
            Assert.Null(reject);
        }

        [Theory]
        [InlineData("0", "true", 0, true)]
        [InlineData("3", "false", 3, false)]
        public void RowAndTick_IsATick(string rawRow, string rawTick, int wantRow, bool wantTick)
        {
            Assert.True(TestCommandUiRouteTrim.TryParse(rawRow, rawTick, null,
                out UiRouteTrimIntent intent, out int row, out bool tick, out _, out string reject));
            Assert.Equal(UiRouteTrimIntent.Tick, intent);
            Assert.Equal(wantRow, row);
            Assert.Equal(wantTick, tick);
            Assert.Null(reject);
        }

        [Theory]
        [InlineData("apply", 0)]
        [InlineData("createpaused", 1)]
        [InlineData("createactivate", 2)]
        [InlineData("cancel", 3)]
        public void EveryPressToken_RoundTrips(string token, int wantIndex)
        {
            RouteTrimPress want = new[] { RouteTrimPress.Apply, RouteTrimPress.CreatePaused,
                RouteTrimPress.CreateAndActivate, RouteTrimPress.Cancel }[wantIndex];
            Assert.True(TestCommandUiRouteTrim.TryParse(null, null, token,
                out UiRouteTrimIntent intent, out _, out _, out RouteTrimPress press, out string reject));
            Assert.Equal(UiRouteTrimIntent.Press, intent);
            Assert.Equal(want, press);
            Assert.Null(reject);
            Assert.Equal(token, TestCommandUiRouteTrim.PressToken(press));
            Assert.Contains(token, TestCommandUiRouteTrim.PressValues);
        }

        [Theory]
        [InlineData("1", "true", "apply", TestCommandUiRouteTrim.ArgConflictReason)]
        [InlineData(null, "true", "cancel", TestCommandUiRouteTrim.ArgConflictReason)]
        [InlineData("1", null, null, TestCommandUiRouteTrim.TickArgMissingReason)]
        [InlineData(null, "false", null, TestCommandUiRouteTrim.TickArgMissingReason)]
        [InlineData("-1", "true", null, TestCommandUiRouteTrim.RowArgInvalidReason)]
        [InlineData("x", "true", null, TestCommandUiRouteTrim.RowArgInvalidReason)]
        [InlineData("1", "yes", null, TestCommandUiRouteTrim.TickArgInvalidReason)]
        [InlineData("1", "True", null, TestCommandUiRouteTrim.TickArgInvalidReason)]
        [InlineData(null, null, "Apply", TestCommandUiRouteTrim.PressArgInvalidReason)]
        [InlineData(null, null, "create", TestCommandUiRouteTrim.PressArgInvalidReason)]
        public void BadArgs_RejectWithTheirReason(string rawRow, string rawTick, string rawPress,
            string wantReason)
        {
            Assert.False(TestCommandUiRouteTrim.TryParse(rawRow, rawTick, rawPress,
                out _, out _, out _, out _, out string reject));
            Assert.Equal(wantReason, reject);
        }

        [Fact]
        public void ModeTokens_AreTheWireWords()
        {
            Assert.Equal("trim", TestCommandUiRouteTrim.ModeToken(RouteTrimWindowMode.Trim));
            Assert.Equal("create", TestCommandUiRouteTrim.ModeToken(RouteTrimWindowMode.Create));
            Assert.Equal("none", TestCommandUiRouteTrim.ModeToken(RouteTrimWindowMode.None));
        }

        [Fact]
        public void Payload_CarriesTheFormInAFixedKeyOrder()
        {
            var payload = TestCommandUiRouteTrim.BuildPayload("read", RouteTrimWindowMode.Create,
                "tree1", 4, "1110", "0111", confirmEnabled: true, open: true);
            Assert.Equal(new[] { "op", "window", "action", "mode", "target", "rows", "ticks",
                                 "tickable", "confirm", "open" },
                payload.Select(kv => kv.Key).ToArray());
            Assert.Equal(new[] { "trim", "routetrim", "read", "create", "tree1", "4", "1110",
                                 "0111", "true", "true" },
                payload.Select(kv => kv.Value).ToArray());
        }

        [Fact]
        public void Payload_EmptyFieldsReadAsDash()
        {
            var payload = TestCommandUiRouteTrim.BuildPayload("cancel", RouteTrimWindowMode.None,
                null, 0, null, "", confirmEnabled: false, open: false);
            var map = payload.ToDictionary(kv => kv.Key, kv => kv.Value);
            Assert.Equal("-", map["target"]);
            Assert.Equal("-", map["ticks"]);
            Assert.Equal("-", map["tickable"]);
            Assert.Equal("none", map["mode"]);
            Assert.Equal("false", map["open"]);
        }

        // ----- op=target window=routetrim -----

        [Fact]
        public void Target_RouteOpensTheTrimForm()
        {
            Assert.True(TestCommandUiState.TryParseTarget(TestCommandUiAction.RouteTrimWindow,
                null, "r1", out UiTargetKind kind, out string value, out string reject));
            Assert.Equal(UiTargetKind.Route, kind);
            Assert.Equal("r1", value);
            Assert.Null(reject);
        }

        [Fact]
        public void Target_MissionOpensTheCreateForm()
        {
            Assert.True(TestCommandUiState.TryParseTarget(TestCommandUiAction.RouteTrimWindow,
                "tree1", null, out UiTargetKind kind, out string value, out string reject));
            Assert.Equal(UiTargetKind.Mission, kind);
            Assert.Equal("tree1", value);
            Assert.Null(reject);
        }

        [Fact]
        public void Target_NeedsExactlyOneSelector()
        {
            Assert.False(TestCommandUiState.TryParseTarget(TestCommandUiAction.RouteTrimWindow,
                "m", "r", out _, out _, out string both));
            Assert.Equal(TestCommandUiState.TargetRouteAndMissionReason, both);
            Assert.False(TestCommandUiState.TryParseTarget(TestCommandUiAction.RouteTrimWindow,
                null, null, out _, out _, out string none));
            Assert.Equal(TestCommandUiState.TargetArgMissingReason, none);
        }

        [Fact]
        public void Target_RefusalTokensAreTheWireWords()
        {
            Assert.Equal("target-route-and-mission", TestCommandUiState.TargetRouteAndMissionReason);
            Assert.Equal("target-not-a-candidate", TestCommandUiState.TargetNotACandidateReason);
            Assert.Equal("target-open-refused", TestCommandUiState.TargetOpenRefusedReason);
        }
    }
}
