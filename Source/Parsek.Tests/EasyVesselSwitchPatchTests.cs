using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

// The members of the mod Easy Vessel Switch 2.3 that Parsek patches, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing here.
namespace EasyVesselSwitchShape
{
    internal sealed class Controller
    {
        private Vessel hovered = null;

        private void HandleVesselSelection()
        {
            if (hovered == null)
            {
                FlightGlobals.SetActiveVessel(hovered);
                return;
            }
            FlightGlobals.ForceSetActiveVessel(hovered);
        }

        private void HandleCameraFocusSelection()
        {
        }
    }

    internal sealed class OtherController
    {
        private Vessel hovered = null;

        private void HandleVesselSelection()
        {
            FlightGlobals.SetActiveVessel(hovered);
        }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// Easy Vessel Switch's click takes the rules of the <c>[</c> / <c>]</c> keys (todo
    /// EASY-VESSEL-SWITCH-SKIPS-GATES): the call replaced in the mod's method and the route of one
    /// click.
    /// </summary>
    [Collection("Sequential")]
    public class EasyVesselSwitchPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public EasyVesselSwitchPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ReFlySwitchGate.ResetForTesting();
        }

        public void Dispose()
        {
            ReFlySwitchGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static List<CodeInstruction> CodeOf(Type controller) =>
            PatchProcessor.GetOriginalInstructions(
                EasyVesselSwitch.Resolve(controller, EasyVesselSwitch.SwitchClickMethod));

        private static List<string> CalledMethods(IEnumerable<CodeInstruction> code) =>
            code.Select(c => c.operand).OfType<System.Reflection.MethodInfo>()
                .Select(m => m.DeclaringType.Name + "." + m.Name)
                .Where(n => n.EndsWith("SetActiveVessel") || n.StartsWith("EasyVesselSwitch.")).ToList();

        [Fact]
        public void SwitchCall_IsReplaced_AndTheRefusableOneIsNot()
        {
            List<CodeInstruction> before = CodeOf(typeof(EasyVesselSwitchShape.Controller));
            Assert.Equal(new[] { "FlightGlobals.SetActiveVessel", "FlightGlobals.ForceSetActiveVessel" }, CalledMethods(before));

            List<CodeInstruction> after = EasyVesselSwitch.ReplaceSwitchCall(before).ToList();
            Assert.Equal(before.Count, after.Count);
            Assert.Equal(new[] { "FlightGlobals.SetActiveVessel", "EasyVesselSwitch.Switch" }, CalledMethods(after));
            Assert.DoesNotContain(logLines, l => l.Contains("[EasyVesselSwitch]"));
        }

        [Fact]
        public void AnotherShape_IsLeftAloneWithAWarning()
        {
            List<CodeInstruction> code = CodeOf(typeof(EasyVesselSwitchShape.OtherController));
            Assert.Equal(new[] { "FlightGlobals.SetActiveVessel" }, CalledMethods(EasyVesselSwitch.ReplaceSwitchCall(code)));
            Assert.Contains(logLines, l => l.Contains("[WARN][EasyVesselSwitch]") && l.Contains("another shape"));
            Assert.Null(EasyVesselSwitch.Resolve(typeof(EasyVesselSwitchShape.OtherController), EasyVesselSwitch.FocusClickMethod));
            Assert.Null(EasyVesselSwitch.Resolve(null, EasyVesselSwitch.SwitchClickMethod));
        }

        [Theory]
        // taken by another patch, refused by the Re-Fly, locked, taken by the pre-switch step; questions asked
        [InlineData(true, true, true, true, "StockSwitch", "")]
        [InlineData(false, true, true, true, "RefuseReFly", "refly")]
        [InlineData(false, false, true, true, "RefuseLocked", "refly locked")]
        [InlineData(false, false, false, true, "PreSwitch", "refly locked preswitch")]
        [InlineData(false, false, false, false, "StockSwitch", "refly locked preswitch")]
        public void Decide_AsksInOrder(bool other, bool refused, bool locked, bool taken, string expected, string asked)
        {
            var questions = new List<string>();
            var route = EasyVesselSwitch.Decide(other,
                () => { questions.Add("refly"); return refused; },
                () => { questions.Add("locked"); return locked; },
                () => { questions.Add("preswitch"); return taken; });
            Assert.Equal(expected, route.ToString());
            Assert.Equal(asked, string.Join(" ", questions));
        }

        [Fact]
        public void ReFlyRefusal_NamesTheClick()
        {
            ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
            {
                Marker = new ReFlySessionMarker { SessionId = "sess-1" },
            };
            Assert.True(ReFlySwitchGate.IsRefused(300u, ReFlySwitchGate.PathEasyVesselSwitch));
            Assert.Contains(logLines, l => l.Contains("[ReFlySession]")
                && l.Contains("Switch refused sess=sess-1 path=easyVesselSwitch target=300 "));
        }

        [Theory]
        [InlineData(typeof(EasyVesselSwitchClickPatch))]
        [InlineData(typeof(EasyVesselSwitchFocusPatch))]
        public void WithoutTheMod_ThePatchesAreSkipped(Type patch)
        {
            var prepare = patch.GetMethod("Prepare",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.Equal(false, prepare.Invoke(null, new object[] { null }));
            Assert.DoesNotContain(logLines, l => l.Contains("[EasyVesselSwitch]"));
        }
    }
}
