using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>MenusKey op=press|bind|status</c>: the Parsek
    /// menus key pressed as a real key, rebound and read (todo PARSEK-MENUS-KEY, lanes KEY-1 /
    /// KEY-2).
    /// </summary>
    [Collection("Sequential")]
    public class TestCommandMenusKeyTests : IDisposable
    {
        private const string Verb = "MenusKey";

        public TestCommandMenusKeyTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static DispatchState At(TestCommandScene scene) => new DispatchState
        {
            Scene = scene,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static ParsedCommand Cmd(string args)
            => TestCommandParser.ParseLine("id=1 cmd=" + Verb + " " + args, 1);

        private static string Value(List<KeyValuePair<string, string>> payload, string key)
            => payload.Single(kv => kv.Key == key).Value;

        // ----- dispatch -----

        [Theory]
        [InlineData("Flight")]
        [InlineData("SpaceCenter")]
        [InlineData("Editor")]
        [InlineData("TrackingStation")]
        public void Dispatch_AnyLoadedGame_Executes(string sceneName)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd("op=status"), At(scene));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void Dispatch_NoGameLoaded_DoesNotExecute()
        {
            var st = At(TestCommandScene.MainMenu);
            st.GameLoaded = false;
            st.SettingsPresent = false;
            Assert.NotEqual(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(Cmd("op=press key=Y"), st).Decision);
        }

        [Fact]
        public void Budget_Requirement_Class_AndMutation()
        {
            Assert.Equal(TestCommandMenusKey.Verb, Verb);
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
            Assert.Equal(VerbSceneRequirement.RequiresGameLoaded, TestCommandDispatcher.RequirementFor(Verb));
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(Verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(Verb));
        }

        // ----- op -----

        [Theory]
        [InlineData("press", "Press")]
        [InlineData("bind", "Bind")]
        [InlineData("status", "Status")]
        public void ParseOp_Accepts(string raw, string expectedName)
        {
            var expected = (MenusKeyOp)Enum.Parse(typeof(MenusKeyOp), expectedName);
            Assert.Null(TestCommandMenusKey.ParseOp(raw, out MenusKeyOp op));
            Assert.Equal(expected, op);
        }

        [Theory]
        [InlineData(null, TestCommandMenusKey.OpArgMissingReason)]
        [InlineData("", TestCommandMenusKey.OpArgMissingReason)]
        [InlineData("Press", TestCommandMenusKey.OpArgInvalidReason)]
        [InlineData("toggle", TestCommandMenusKey.OpArgInvalidReason)]
        public void ParseOp_Refuses(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandMenusKey.ParseOp(raw, out MenusKeyOp op));
            Assert.Equal(MenusKeyOp.None, op);
        }

        // ----- key names and the virtual-key map -----

        [Theory]
        [InlineData("Y", KeyCode.Y)]
        [InlineData("Alpha1", KeyCode.Alpha1)]
        [InlineData("F5", KeyCode.F5)]
        [InlineData("None", KeyCode.None)]
        [InlineData("Keypad1", KeyCode.Keypad1)]
        public void TryParseKeyCodeName_AcceptsMemberNames(string raw, KeyCode expected)
        {
            Assert.True(TestCommandMenusKey.TryParseKeyCodeName(raw, out KeyCode code));
            Assert.Equal(expected, code);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("y")]
        [InlineData("121")]
        [InlineData("Y,Z")]
        [InlineData(" Y")]
        [InlineData("NotAKey")]
        public void TryParseKeyCodeName_RefusesOthers(string raw)
        {
            Assert.False(TestCommandMenusKey.TryParseKeyCodeName(raw, out KeyCode code));
            Assert.Equal(KeyCode.None, code);
        }

        [Theory]
        [InlineData(KeyCode.A, 0x41)]
        [InlineData(KeyCode.K, 0x4B)]
        [InlineData(KeyCode.P, 0x50)]
        [InlineData(KeyCode.Y, 0x59)]
        [InlineData(KeyCode.Z, 0x5A)]
        [InlineData(KeyCode.Alpha0, 0x30)]
        [InlineData(KeyCode.Alpha9, 0x39)]
        [InlineData(KeyCode.F1, 0x70)]
        [InlineData(KeyCode.F12, 0x7B)]
        [InlineData(KeyCode.Comma, 0xBC)]
        [InlineData(KeyCode.Period, 0xBE)]
        [InlineData(KeyCode.Slash, 0xBF)]
        public void TryMapVirtualKey_MapsTheSupportedKeys(KeyCode code, int vk)
        {
            Assert.True(TestCommandMenusKey.TryMapVirtualKey(code, out ushort mapped));
            Assert.Equal(vk, mapped);
        }

        [Fact]
        public void TryMapVirtualKey_CoversEveryLetterDigitFunctionAndWarpKey()
        {
            int mapped = 0;
            foreach (KeyCode code in Enum.GetValues(typeof(KeyCode)))
                if (TestCommandMenusKey.TryMapVirtualKey(code, out _)) mapped++;
            Assert.Equal(26 + 10 + 12 + 3, mapped);
        }

        [Theory]
        [InlineData(KeyCode.None)]
        [InlineData(KeyCode.F13)]
        [InlineData(KeyCode.Space)]
        [InlineData(KeyCode.Keypad1)]
        [InlineData(KeyCode.LeftShift)]
        [InlineData(KeyCode.Mouse0)]
        public void TryMapVirtualKey_RefusesOthers(KeyCode code)
        {
            Assert.False(TestCommandMenusKey.TryMapVirtualKey(code, out ushort vk));
            Assert.Equal(0, vk);
        }

        [Fact]
        public void ParsePressArgs_AcceptsASupportedKey()
        {
            Assert.Null(TestCommandMenusKey.ParsePressArgs("P", out KeyCode code, out ushort vk));
            Assert.Equal(KeyCode.P, code);
            Assert.Equal(0x50, vk);
        }

        [Theory]
        [InlineData(null, TestCommandMenusKey.KeyArgMissingReason)]
        [InlineData("", TestCommandMenusKey.KeyArgMissingReason)]
        [InlineData("y", TestCommandMenusKey.KeyArgInvalidReason)]
        [InlineData("Space", TestCommandMenusKey.KeyArgInvalidReason)]
        [InlineData("None", TestCommandMenusKey.KeyArgInvalidReason)]
        [InlineData("89", TestCommandMenusKey.KeyArgInvalidReason)]
        public void ParsePressArgs_Refuses(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandMenusKey.ParsePressArgs(raw, out KeyCode code, out ushort vk));
            Assert.Equal(KeyCode.None, code);
            Assert.Equal(0, vk);
        }

        [Theory]
        [InlineData("K", null, KeyCode.K, KeyCode.None)]
        [InlineData("K", "None", KeyCode.K, KeyCode.None)]
        [InlineData("Y", "F5", KeyCode.Y, KeyCode.F5)]
        [InlineData("Space", "LeftAlt", KeyCode.Space, KeyCode.LeftAlt)]
        public void ParseBindArgs_Accepts(string p, string s, KeyCode primary, KeyCode secondary)
        {
            Assert.Null(TestCommandMenusKey.ParseBindArgs(p, s, out KeyCode gotP, out KeyCode gotS));
            Assert.Equal(primary, gotP);
            Assert.Equal(secondary, gotS);
        }

        [Theory]
        [InlineData(null, null, TestCommandMenusKey.PrimaryArgMissingReason)]
        [InlineData("", null, TestCommandMenusKey.PrimaryArgMissingReason)]
        [InlineData("None", null, TestCommandMenusKey.PrimaryArgInvalidReason)]
        [InlineData("k", null, TestCommandMenusKey.PrimaryArgInvalidReason)]
        [InlineData("K", "", TestCommandMenusKey.SecondaryArgInvalidReason)]
        [InlineData("K", "none", TestCommandMenusKey.SecondaryArgInvalidReason)]
        public void ParseBindArgs_Refuses(string p, string s, string reason)
        {
            Assert.Equal(reason, TestCommandMenusKey.ParseBindArgs(p, s, out KeyCode gotP, out KeyCode gotS));
            Assert.Equal(KeyCode.None, gotP);
            Assert.Equal(KeyCode.None, gotS);
        }

        // ----- scene -----

        [Theory]
        [InlineData("Press", "Flight", null)]
        [InlineData("Press", "SpaceCenter", null)]
        [InlineData("Press", "Editor", TestCommandMenusKey.WrongSceneReason)]
        [InlineData("Press", "TrackingStation", TestCommandMenusKey.WrongSceneReason)]
        [InlineData("Status", "Flight", null)]
        [InlineData("Status", "SpaceCenter", null)]
        [InlineData("Status", "Editor", TestCommandMenusKey.WrongSceneReason)]
        [InlineData("Bind", "Editor", null)]
        [InlineData("Bind", "TrackingStation", null)]
        [InlineData("Bind", "Flight", null)]
        public void DecideScene(string opName, string sceneName, string expected)
        {
            var op = (MenusKeyOp)Enum.Parse(typeof(MenusKeyOp), opName);
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            Assert.Equal(expected, TestCommandMenusKey.DecideScene(op, scene));
        }

        // ----- the posted message -----

        [Fact]
        public void BuildKeyLParam_DownAndUp()
        {
            // Y's set-1 scan code is 0x15.
            Assert.Equal(0x00150001u, TestCommandMenusKey.BuildKeyLParam(0x15, keyUp: false));
            Assert.Equal(0xC0150001u, TestCommandMenusKey.BuildKeyLParam(0x15, keyUp: true));
            // Only the low byte of the scan code is used.
            Assert.Equal(0x00FF0001u, TestCommandMenusKey.BuildKeyLParam(0x1FF, keyUp: false));
            Assert.Equal(0x00000001u, TestCommandMenusKey.BuildKeyLParam(0, keyUp: false));
        }

        [Fact]
        public void Native_OffWindows_PostsNothingAndNeverThrows()
        {
            Assert.False(MenusKeyNative.PostKey(IntPtr.Zero, 0x59, 0x15, keyUp: false));
            if (!OwnProcessWindowFinder.IsWindowsHost())
            {
                Assert.Equal(0u, MenusKeyNative.ScanCodeFor(0x59));
                Assert.False(MenusKeyNative.PostKey(new IntPtr(1), 0x59, 0x15, keyUp: false));
            }
        }

        // ----- the poll -----

        [Theory]
        // Down phase: release once seen, or when the frames or the budget run out.
        [InlineData("AwaitDown", false, false, 0, false, "NotYet")]
        [InlineData("AwaitDown", false, false, 119, false, "NotYet")]
        [InlineData("AwaitDown", true, false, 0, false, "ReleaseKey")]
        [InlineData("AwaitDown", false, false, 120, false, "ReleaseKey")]
        [InlineData("AwaitDown", false, false, 3, true, "ReleaseKey")]
        // Up phase: answer once released; a never-seen key is NotSeen however it ends.
        [InlineData("AwaitUp", false, true, 0, false, "Ok")]
        [InlineData("AwaitUp", false, false, 0, false, "NotSeen")]
        [InlineData("AwaitUp", true, true, 5, false, "NotYet")]
        [InlineData("AwaitUp", true, true, 120, false, "NotReleased")]
        [InlineData("AwaitUp", true, true, 5, true, "NotReleased")]
        [InlineData("AwaitUp", true, false, 120, false, "NotSeen")]
        public void DecidePoll(string phaseName, bool held, bool seen, int frames, bool expired,
            string expectedName)
        {
            var phase = (MenusKeyPressPhase)Enum.Parse(typeof(MenusKeyPressPhase), phaseName);
            var expected = (MenusKeyPollAction)Enum.Parse(typeof(MenusKeyPollAction), expectedName);
            Assert.Equal(expected, TestCommandMenusKey.DecidePoll(phase, held, seen, frames, expired));
        }

        // ----- lines and payloads -----

        [Fact]
        public void FormatPressLine_OkAndError()
        {
            Assert.Equal("menuskey press key=Y seen=true frames=2 menus=open scene=FLIGHT map=true binding=Y/None",
                TestCommandMenusKey.FormatPressLine("Y", true, 2, true, "FLIGHT", true, "Y/None", null));
            Assert.Equal("menuskey press key=P seen=false frames=120 menus=closed scene=SPACECENTER"
                + " map=false binding=K/None reason=menuskey-key-not-seen",
                TestCommandMenusKey.FormatPressLine("P", false, 120, false, "SPACECENTER", false, "K/None",
                    TestCommandMenusKey.KeyNotSeenReason));
        }

        [Fact]
        public void FormatBindAndStatusLines()
        {
            Assert.Equal("menuskey bind key=K/None stored=K/None",
                TestCommandMenusKey.FormatBindLine("K/None", "K/None"));
            Assert.Equal("menuskey bind key=Y/None stored=-",
                TestCommandMenusKey.FormatBindLine("Y/None", null));
            Assert.Equal("menuskey status key=Y/None menus=closed scene=FLIGHT stored=-",
                TestCommandMenusKey.FormatStatusLine("Y/None", false, "FLIGHT", null));
            Assert.Equal("Y/None", TestCommandMenusKey.FormatKeyPair("Y", null));
            Assert.Equal("K/F5", TestCommandMenusKey.FormatKeyPair("K", "F5"));
        }

        [Fact]
        public void Payloads()
        {
            var press = TestCommandMenusKey.BuildPressPayload("Y", 0x59, 1, 2, true, "Y/None", "FLIGHT");
            Assert.Equal(new[] { "op", "key", "vk", "seen", "frames", "releaseFrames", "menus", "binding", "scene" },
                press.Select(kv => kv.Key).ToArray());
            Assert.Equal("press", Value(press, "op"));
            Assert.Equal("89", Value(press, "vk"));
            Assert.Equal("true", Value(press, "seen"));
            Assert.Equal("open", Value(press, "menus"));

            var bind = TestCommandMenusKey.BuildBindPayload("K/None", "K/None");
            Assert.Equal("bind", Value(bind, "op"));
            Assert.Equal("K/None", Value(bind, "key"));
            Assert.Equal("K/None", Value(bind, "stored"));

            var status = TestCommandMenusKey.BuildStatusPayload("Y/None", false, "SPACECENTER", null);
            Assert.Equal("status", Value(status, "op"));
            Assert.Equal("closed", Value(status, "menus"));
            Assert.Equal("SPACECENTER", Value(status, "scene"));
            Assert.Equal("-", Value(status, "stored"));
        }

        [Fact]
        public void ReasonArrays_ListEveryConstantOnceInOrder()
        {
            Assert.Equal(new[]
            {
                TestCommandMenusKey.OpArgMissingReason, TestCommandMenusKey.OpArgInvalidReason,
                TestCommandMenusKey.KeyArgMissingReason, TestCommandMenusKey.KeyArgInvalidReason,
                TestCommandMenusKey.PrimaryArgMissingReason, TestCommandMenusKey.PrimaryArgInvalidReason,
                TestCommandMenusKey.SecondaryArgInvalidReason, TestCommandMenusKey.WrongSceneReason,
                TestCommandMenusKey.NotWindowsReason, TestCommandMenusKey.WindowNotFoundReason,
                TestCommandMenusKey.PostFailedReason,
            }, TestCommandMenusKey.Reasons);
            Assert.Equal(new[] { TestCommandMenusKey.KeyNotSeenReason, TestCommandMenusKey.KeyNotReleasedReason },
                TestCommandMenusKey.ErrorReasons);
            Assert.All(TestCommandMenusKey.Reasons.Concat(TestCommandMenusKey.ErrorReasons),
                r => Assert.StartsWith("menuskey-", r));
        }
    }
}
