using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

// The members of the mod Haystack ReContinued 0.5.7.7 that Parsek reads, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing here.
namespace HaystackLookalike
{
    internal abstract class HaystackContinued
    {
        internal class VesselListController
        {
            private Dictionary<string, int> vesselTypeCounts = new Dictionary<string, int>();
            internal Dictionary<string, int> Counts => vesselTypeCounts;
            public void FetchVesselList() { }
            private void removeFilteredVesslesFromList(List<Vessel> list) { }
        }

        internal class BottomButtons
        {
            internal Vessel Selected = null;
            private bool isFlyButtonDisabled() => Selected == null;
            private Vessel getSelectedVessel() => Selected;
        }

        internal class ExpandedVesselInfo
        {
            internal bool popupDialog = true;
            internal Vessel Ship = null;
            private Vessel currentVessel => Ship;
            private void TerminateVessel() { }
            private void OnDialogDismiss() { popupDialog = false; }
            private void drawVessel() { }
        }

        private static IEnumerator SwitchToVessel(Vessel vessel) { yield break; }
    }

    internal static class HSUtils
    {
        internal static void SwitchAndFly(Vessel vessel) { }
    }

    internal sealed class OtherList
    {
        private List<string> vesselTypeCounts = new List<string>();
        internal int Counts => vesselTypeCounts.Count;
        public void FetchVesselList() { }
        private void removeFilteredVesslesFromList(List<Vessel> list, bool all) { }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// The ship list of the mod Haystack takes Parsek's rules (todo HAYSTACK-LIST-SKIPS-THE-RULES):
    /// the members the patches hook, the counts beside its filters, and the ships its Go and
    /// Terminate are refused for.
    /// </summary>
    [Collection("Sequential")]
    public class HaystackPatchesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public HaystackPatchesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static HaystackShape Lookalike(Type list = null) => new HaystackShape(
            typeof(HaystackLookalike.HaystackContinued),
            list ?? typeof(HaystackLookalike.HaystackContinued.VesselListController),
            typeof(HaystackLookalike.HaystackContinued.BottomButtons),
            typeof(HaystackLookalike.HaystackContinued.ExpandedVesselInfo),
            typeof(HaystackLookalike.HSUtils));

        [Fact]
        public void Shape_FindsEveryMember()
        {
            HaystackShape shape = Lookalike();
            Assert.NotNull(shape.Filter);
            Assert.NotNull(shape.Fetch);
            Assert.NotNull(shape.Switch);
            Assert.NotNull(shape.SpaceCenterGo);
            Assert.NotNull(shape.GoDisabled);
            Assert.NotNull(shape.Terminate);
            Assert.NotNull(shape.DrawShip);

            var list = new HaystackLookalike.HaystackContinued.VesselListController();
            Assert.Same(list.Counts, shape.CountsOf(list));
            var info = new HaystackLookalike.HaystackContinued.ExpandedVesselInfo();
            Assert.Null((object)shape.ShipOf(info));
            shape.Dismiss(info);
            Assert.False(info.popupDialog);
            Assert.Null((object)shape.SelectedOf(new HaystackLookalike.HaystackContinued.BottomButtons()));
        }

        [Fact]
        public void Shape_AnotherMember_SwitchesOnlyItsRuleOff()
        {
            HaystackShape shape = Lookalike(typeof(HaystackLookalike.OtherList));
            Assert.Null(shape.Filter);
            Assert.Null(shape.Fetch);
            Assert.NotNull(shape.Terminate);

            var none = new HaystackShape(null, null, null, null, null);
            Assert.Null(none.Switch);
            Assert.Null(none.DrawShip);
        }

        [Fact]
        public void WithoutTheMod_EveryPatchIsSkipped()
        {
            Assert.Null(Haystack.Shape);
            Type[] patches = new[] { typeof(HaystackList), typeof(HaystackGo), typeof(HaystackTerminate) }
                .SelectMany(t => t.GetNestedTypes(BindingFlags.NonPublic))
                .Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0).ToArray();
            Assert.Equal(7, patches.Length);
            foreach (Type patch in patches)
                Assert.Equal(false, patch.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { null }));
            Assert.DoesNotContain(logLines, l => l.Contains("[Haystack]"));
        }

        [Fact]
        public void TakeOut_CountsAsTheModDoes()
        {
            var counts = new Dictionary<string, int> { { "Ship", 3 }, { "Probe", 1 } };
            HaystackList.TakeOut(counts, "Ship");
            HaystackList.TakeOut(counts, "Probe");
            HaystackList.TakeOut(counts, "Lander");
            Assert.Equal(2, counts["Ship"]);
            Assert.Single(counts);
        }

        [Fact]
        public void KeptOut_ReadsNoGameForAMissingEntry() => Assert.False(HaystackList.IsKeptOut(null));

        [Fact]
        public void Go_IsGreyOnlyWhereAPressIsRefused()
        {
            var grey = Enum.GetValues(typeof(KerbalEngineerSwitch.PressPath)).Cast<KerbalEngineerSwitch.PressPath>()
                .Where(HaystackGo.IsRefusal).ToArray();
            Assert.Equal(new[] { KerbalEngineerSwitch.PressPath.RefuseRewatch, KerbalEngineerSwitch.PressPath.RefuseReFly }, grey);
        }

        [Theory]
        // replay, rewatch, own ship during a watch, refused by the Re-Fly, claimed
        [InlineData(false, false, false, false, false, "None")]
        [InlineData(true, true, false, false, true, "Replay")]
        [InlineData(false, true, true, false, true, "Rewatch")]
        [InlineData(false, false, true, false, false, "OwnShipDuringWatch")]
        [InlineData(false, false, false, true, true, "ReFly")]
        [InlineData(false, false, false, false, true, "Claimed")]
        public void Terminate_RefusalMatrix(bool replay, bool rewatch, bool own, bool reFly, bool claimed, string expected)
        {
            Assert.Equal(expected, HaystackTerminate.Decide(replay, rewatch, own, reFly, () => claimed).ToString());
        }

        private static List<CodeInstruction> DrawCode(int comparisons)
        {
            MethodInfo active = AccessTools.PropertyGetter(typeof(FlightGlobals), nameof(FlightGlobals.ActiveVessel));
            MethodInfo differs = AccessTools.Method(typeof(UnityEngine.Object), "op_Inequality");
            var code = new List<CodeInstruction> { new CodeInstruction(OpCodes.Ldnull), new CodeInstruction(OpCodes.Call, differs) };
            for (int i = 0; i < comparisons; i++)
            {
                code.Add(new CodeInstruction(OpCodes.Call, active));
                code.Add(new CodeInstruction(OpCodes.Call, differs));
            }
            code.Add(new CodeInstruction(OpCodes.Ret));
            return code;
        }

        [Fact]
        public void TerminateButton_CheckIsReplacedOnce()
        {
            MethodInfo shows = AccessTools.Method(typeof(HaystackTerminate), nameof(HaystackTerminate.ShowsButton));
            List<CodeInstruction> code = HaystackTerminate.ReplaceCheck(DrawCode(1));
            Assert.Equal(1, code.Count(c => c.Calls(shows)));
            Assert.True(code[3].Calls(shows), "the comparison with the active vessel was not the one replaced");
            Assert.DoesNotContain(logLines, l => l.Contains("[Haystack]"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void TerminateButton_UnknownCodeIsLeftAsItIs(int comparisons)
        {
            List<CodeInstruction> before = DrawCode(comparisons), after = HaystackTerminate.ReplaceCheck(DrawCode(comparisons));
            Assert.Equal(before.Select(c => c.operand), after.Select(c => c.operand));
            Assert.Contains(logLines, l => l.Contains("[WARN][Haystack]") && l.Contains("comparisons found=" + comparisons));
        }

        // catches: the switch made before the rules are asked, or an intent left armed when
        // stock refuses the switch.
        [Fact]
        public void Go_InFlight_AsksTheRulesFirst()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "HaystackPatches.cs"));
            string body = FarWatchSource.Body(src, "private static IEnumerator SwitchByTheRules(Vessel target)");
            int gates = body.IndexOf("PrepareOwnedVesselSwitch(", StringComparison.Ordinal);
            int refused = body.IndexOf("if (!switches) yield break;", StringComparison.Ordinal);
            int switched = body.IndexOf("FlightGlobals.SetActiveVessel(target);", StringComparison.Ordinal);
            int cleared = body.IndexOf("ClearUnconsumedIntent(", StringComparison.Ordinal);
            Assert.True(gates >= 0 && refused > gates && switched > refused && cleared > switched,
                $"gates={gates} refused={refused} switched={switched} cleared={cleared}");
        }

        // catches: the ghosts left in the live list, or no intent armed, when the mod saves and
        // flies by the ship's place in that list.
        [Fact]
        public void Go_AtTheSpaceCenter_PreparesTheSwitchAfterTheRefusal()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "HaystackPatches.cs"));
            string body = FarWatchSource.Body(src.Substring(src.IndexOf("class SpaceCenterPatch", StringComparison.Ordinal)),
                "static bool Prefix(Vessel __0)");
            int refused = body.IndexOf("if (AlarmAppSwitchTo.Refuses(decision)) return false;", StringComparison.Ordinal);
            int prepared = body.IndexOf("PrepareNonFlightSwitch(pid, Haystack.GoLabel);", StringComparison.Ordinal);
            Assert.True(refused >= 0 && prepared > refused, $"refused={refused} prepared={prepared}");
        }
    }
}
