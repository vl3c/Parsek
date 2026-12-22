using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Coverage for the <c>EvaGroundScience action=swap</c> construction seam (lane EVA-20,
    /// todo EVA-CONSTRUCTION-PICKUP-MULTIPART-LANE): the pure decision core, the stock members
    /// the applier reaches by reflection, and the stock IL of <c>DropPartInput</c> /
    /// <c>PickupPartInput</c> the armed-frame press swaps (each read must exist exactly once).
    /// </summary>
    public class TestCommandEvaConstructionSwapTests
    {
        // ---------------------------------------------------------------- parse

        [Fact]
        public void TryParseAction_AcceptsSwap()
        {
            Assert.True(TestCommandEvaGroundScience.TryParseAction("swap", out var a));
            Assert.Equal(EvaGroundScienceAction.Swap, a);
            Assert.Equal("swap", TestCommandEvaGroundScience.ActionToken(EvaGroundScienceAction.Swap));
            Assert.False(TestCommandEvaGroundScience.TryParseAction("Swap", out _));
            Assert.False(TestCommandEvaGroundScience.TryParseAction("swapPart", out _));
        }

        [Fact]
        public void TryValidateSwapArgs_NeedsThePartAndTheTarget()
        {
            Assert.True(TestCommandEvaConstructionSwap.TryValidateSwapArgs("batteryBankMini", "solarPanels5", out string e));
            Assert.Null(e);
            Assert.False(TestCommandEvaConstructionSwap.TryValidateSwapArgs(null, "solarPanels5", out e));
            Assert.Equal("missing-part", e);
            Assert.False(TestCommandEvaConstructionSwap.TryValidateSwapArgs("-", "solarPanels5", out e));
            Assert.Equal("missing-part", e);
            Assert.False(TestCommandEvaConstructionSwap.TryValidateSwapArgs("batteryBankMini", null, out e));
            Assert.Equal("swap-target-missing", e);
            Assert.False(TestCommandEvaConstructionSwap.TryValidateSwapArgs("batteryBankMini", "", out e));
            Assert.Equal("swap-target-missing", e);
        }

        // ---------------------------------------------------------------- target choice

        private static SwapCandidate C(int index, string name, double distance, bool loose = true,
            int children = 0, bool cargo = true, bool crew = false, int vesselParts = 16)
            => new SwapCandidate
            {
                Index = index,
                PartName = name,
                DistanceMeters = distance,
                IsLooseVessel = loose,
                ChildCount = children,
                HasCargoModule = cargo,
                HasCrew = crew,
                VesselPartCount = vesselParts,
            };

        [Fact]
        public void ChooseSwapTarget_NearestPickableLooseInRange_TiesKeepTheLowerIndex()
        {
            var cands = new[]
            {
                C(0, "solarPanels5", 4.0),
                C(1, "batteryBankMini", 1.0),
                C(2, "solarPanels5", 2.5),
                C(3, "solarPanels5", 2.5),
                C(4, "solarPanels5", 1.0, loose: false),
            };
            SwapTargetChoice c = TestCommandEvaConstructionSwap.ChooseSwapTarget(cands, "solarPanels5", 5.0);
            Assert.Equal(SwapTargetDecision.Found, c.Decision);
            Assert.Equal(2, c.Candidate.Index);
            Assert.Equal(16, c.Candidate.VesselPartCount);
            Assert.Equal(2.5, c.NearestDistanceMeters);
        }

        [Fact]
        public void ChooseSwapTarget_NamesEachRefusal()
        {
            Assert.Equal(SwapTargetDecision.NotFound, TestCommandEvaConstructionSwap.ChooseSwapTarget(
                new[] { C(0, "batteryBankMini", 1.0) }, "solarPanels5", 5.0).Decision);
            Assert.Equal(SwapTargetDecision.NotFound, TestCommandEvaConstructionSwap.ChooseSwapTarget(
                null, "solarPanels5", 5.0).Decision);
            Assert.Equal(SwapTargetDecision.NotLoose, TestCommandEvaConstructionSwap.ChooseSwapTarget(
                new[] { C(0, "solarPanels5", 1.0, loose: false) }, "solarPanels5", 5.0).Decision);
            foreach (SwapCandidate refused in new[]
            {
                C(0, "solarPanels5", 1.0, children: 1),
                C(0, "solarPanels5", 1.0, cargo: false),
                C(0, "solarPanels5", 1.0, crew: true),
            })
            {
                Assert.Equal(SwapTargetDecision.NotPickable, TestCommandEvaConstructionSwap.ChooseSwapTarget(
                    new[] { refused }, "solarPanels5", 5.0).Decision);
            }
            SwapTargetChoice far = TestCommandEvaConstructionSwap.ChooseSwapTarget(
                new[] { C(0, "solarPanels5", 9.0), C(1, "solarPanels5", 7.0) }, "solarPanels5", 5.0);
            Assert.Equal(SwapTargetDecision.OutOfRange, far.Decision);
            Assert.Equal(7.0, far.NearestDistanceMeters);
            // At exactly the range stock's strict comparison refuses it.
            Assert.Equal(SwapTargetDecision.OutOfRange, TestCommandEvaConstructionSwap.ChooseSwapTarget(
                new[] { C(0, "solarPanels5", 5.0) }, "solarPanels5", 5.0).Decision);

            Assert.Equal("swap-target-not-found", TestCommandEvaConstructionSwap.SwapRefusalReason(SwapTargetDecision.NotFound));
            Assert.Equal("swap-target-not-loose", TestCommandEvaConstructionSwap.SwapRefusalReason(SwapTargetDecision.NotLoose));
            Assert.Equal("swap-target-not-pickable", TestCommandEvaConstructionSwap.SwapRefusalReason(SwapTargetDecision.NotPickable));
            Assert.Equal("out-of-range", TestCommandEvaConstructionSwap.SwapRefusalReason(SwapTargetDecision.OutOfRange));
            Assert.Null(TestCommandEvaConstructionSwap.SwapRefusalReason(SwapTargetDecision.Found));
        }

        // ---------------------------------------------------------------- pose decisions

        [Fact]
        public void IsPlacementValidForHover_FollowsStocksRule()
        {
            Assert.True(TestCommandEvaConstructionSwap.IsPlacementValidForHover(false, false, false));
            Assert.False(TestCommandEvaConstructionSwap.IsPlacementValidForHover(true, false, false));
            Assert.True(TestCommandEvaConstructionSwap.IsPlacementValidForHover(true, true, false));
            Assert.True(TestCommandEvaConstructionSwap.IsPlacementValidForHover(true, false, true));
        }

        [Fact]
        public void IsSurfaceAttachTarget_NeedsBothSides()
        {
            Assert.True(TestCommandEvaConstructionSwap.IsSurfaceAttachTarget(true, true));
            Assert.False(TestCommandEvaConstructionSwap.IsSurfaceAttachTarget(true, false));
            Assert.False(TestCommandEvaConstructionSwap.IsSurfaceAttachTarget(false, true));
            Assert.False(TestCommandEvaConstructionSwap.IsSurfaceAttachTarget(false, false));
        }

        [Fact]
        public void DecideSwapPose_FollowsStockOrder()
        {
            Assert.Equal(SwapPoseVerdict.NoHeldPart, TestCommandEvaConstructionSwap.DecideSwapPose(false, true, false, 3));
            Assert.Equal(SwapPoseVerdict.AttachPossible, TestCommandEvaConstructionSwap.DecideSwapPose(true, true, false, 3));
            Assert.Equal(SwapPoseVerdict.PlacementInvalid, TestCommandEvaConstructionSwap.DecideSwapPose(true, false, false, 3));
            Assert.Equal(SwapPoseVerdict.Blocked, TestCommandEvaConstructionSwap.DecideSwapPose(true, false, true, 1));
            Assert.Equal(SwapPoseVerdict.Ready, TestCommandEvaConstructionSwap.DecideSwapPose(true, false, true, 0));
        }

        [Fact]
        public void PoseBearingDegrees_CyclesEveryRePoseWindow()
        {
            int w = TestCommandEvaConstructionSwap.RePoseChecks;
            Assert.Equal(0.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(-5));
            Assert.Equal(0.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(0));
            Assert.Equal(0.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(w - 1));
            Assert.Equal(90.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(w));
            Assert.Equal(-90.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(2 * w));
            Assert.Equal(0.0, TestCommandEvaConstructionSwap.PoseBearingDegrees(3 * w));
        }

        [Fact]
        public void DecideSwapProgress_TakenWaitPressAndEachFailure()
        {
            const string held = "batteryBankMini";
            const string target = "solarPanels5";
            int gap = TestCommandEvaConstruction.FramesBetweenPresses;
            // The target's vessel gone and the target in hand wins over everything.
            Assert.Equal(SwapProgress.Taken,
                TestCommandEvaConstructionSwap.DecideSwapProgress(false, target, held, target, 1, 1));
            // A vessel gone but the inventory part still in hand is not a pick-up.
            Assert.Equal(SwapProgress.Wait,
                TestCommandEvaConstructionSwap.DecideSwapProgress(false, held, held, target, 1, 1));
            Assert.Equal(SwapProgress.Wait,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, null, held, target, 1, gap - 1));
            Assert.Equal(SwapProgress.KeepPressing,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, held, held, target, 0, int.MaxValue));
            Assert.Equal(SwapProgress.KeepPressing,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, held, held, target, 1, gap));
            Assert.Equal(SwapProgress.PickupNotTaken,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, null, held, target, 1, gap));
            // The vessel gone and the hand empty waits for the cargo hand-over, then fails.
            int ui = TestCommandEvaConstruction.UiWaitFrames;
            Assert.Equal(SwapProgress.Wait,
                TestCommandEvaConstructionSwap.DecideSwapProgress(false, null, held, target, 1, ui - 1));
            Assert.Equal(SwapProgress.PickupNotTaken,
                TestCommandEvaConstructionSwap.DecideSwapProgress(false, null, held, target, 1, ui));
            Assert.Equal(SwapProgress.HeldLost,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, null, held, target, 0, int.MaxValue));
            Assert.Equal(SwapProgress.HeldOther,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, "fuelTankSmallFlat", held, target, 1, gap));
            // The target in hand while its vessel still stands is not Taken.
            Assert.Equal(SwapProgress.HeldOther,
                TestCommandEvaConstructionSwap.DecideSwapProgress(true, target, held, target, 1, gap));
        }

        [Fact]
        public void FormatSwapCheckLine_IsGrepStableAndInvariant()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = TestCommandEvaConstructionSwap.FormatSwapCheckLine(12, SwapPoseVerdict.Blocked,
                    false, null, true, 2, "roverBody+wheel", 90.0, 2.0616, "solarPanels5", 4242u);
                Assert.Equal("evagroundscience swap check n=12 verdict=Blocked attachPossible=false "
                    + "potentialParent=<none> placementValid=true blockers=2 blockerNames=roverBody+wheel "
                    + "bearing=90.00 offset=2.06 hovered=solarPanels5 hoveredPid=4242", line);
                string empty = TestCommandEvaConstructionSwap.FormatSwapCheckLine(1, SwapPoseVerdict.NoHeldPart,
                    false, null, false, 0, null, double.NaN, double.NaN, null, 0u);
                Assert.Contains("bearing=nan offset=nan hovered=<none> hoveredPid=0", empty);
                Assert.Contains("blockerNames=<none>", empty);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void BuildCompletePayload_AddsThePartCountTheDropAndItsVessel()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                List<KeyValuePair<string, string>> p = TestCommandEvaConstructionSwap.BuildCompletePayload(
                    "solarPanels5", 7u, 1871615455u, 2, 1, 3.25, 16, "batteryBankMini", 555u);
                Assert.Equal(new[] { "action", "part", "partPid", "vesselPid", "slot", "presses", "distance",
                    "vesselParts", "dropped", "droppedVesselPid" }, p.Select(kv => kv.Key).ToArray());
                Assert.Equal("swap", p[0].Value);
                Assert.Equal("solarPanels5", p[1].Value);
                Assert.Equal("1871615455", p[3].Value);
                Assert.Equal("3.25", p[6].Value);
                Assert.Equal("16", p[7].Value);
                Assert.Equal("batteryBankMini", p[8].Value);
                Assert.Equal("555", p[9].Value);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        // ---------------------------------------------------------------- IL site matching

        [Fact]
        public void KeyUpSite_MatchesOnlyTheKeyCodeOverload()
        {
            Type input = AccessTools.TypeByName("UnityEngine.Input");
            Assert.NotNull(input);
            MethodInfo byCode = input.GetMethod("GetKeyUp", new[] { typeof(KeyCode) });
            MethodInfo byName = input.GetMethod("GetKeyUp", new[] { typeof(string) });
            MethodInfo keyDown = input.GetMethod("GetKeyDown", new[] { typeof(KeyCode) });
            Assert.NotNull(byCode);
            Assert.NotNull(byName);
            EvaIlSite site = TestCommandEvaConstructionSwap.KeyUpSite;
            Assert.True(TestCommandEvaConstruction.MatchesSite(OpCodes.Call, byCode, site));
            Assert.False(TestCommandEvaConstruction.MatchesSite(OpCodes.Call, byName, site));
            Assert.False(TestCommandEvaConstruction.MatchesSite(OpCodes.Call, keyDown, site));
            Assert.False(TestCommandEvaConstruction.MatchesSite(OpCodes.Ldftn, byCode, site));
        }

        private static MethodInfo EditorMethod(string name)
        {
            MethodInfo m = AccessTools.Method(typeof(EVAConstructionModeEditor), name);
            Assert.True(m != null, "EVAConstructionModeEditor." + name + " missing from stock");
            return m;
        }

        [Fact]
        public void StockDropAndPickupInput_ReadEverySwappedSiteExactlyOnce()
        {
            foreach (bool drop in new[] { true, false })
            {
                MethodInfo m = EditorMethod(drop
                    ? EvaConstructionInputInjection.DropPartInputName
                    : EvaConstructionInputInjection.PickupPartInputName);
                EvaIlSite[] sites = drop
                    ? TestCommandEvaConstructionSwap.DropPartInputSites
                    : TestCommandEvaConstructionSwap.PickupPartInputSites;
                Dictionary<string, int> counts = TestCommandEvaConstruction.CountSites(PatchProcessor.ReadMethodBody(m), sites);
                Assert.Equal(1, counts["GetKeyUp"]);
                Assert.True(TestCommandEvaConstruction.FirstBadSite(counts, sites) == null,
                    m.Name + " site counts: " + TestCommandEvaConstruction.FormatSiteCounts(counts, sites));
                Assert.True(EvaConstructionInputInjection.PreScan(m, sites, out string bad, out _));
                Assert.Null(bad);
            }
            // PickupPartInput's two hovered-part reads are answered by the field write, not
            // swapped: pin that they are reads of the static field the prefix writes.
            Dictionary<string, int> hovered = TestCommandEvaConstruction.CountSites(
                PatchProcessor.ReadMethodBody(EditorMethod(EvaConstructionInputInjection.PickupPartInputName)),
                new[] { TestCommandEvaConstruction.HoveredPartSite });
            Assert.True(hovered[TestCommandEvaConstruction.HoveredPartSite.Name] >= 1);
        }

        /// <summary>The swap shims keep each read's stack shape, over stock's real IL.</summary>
        [Fact]
        public void Swap_OverStockDropAndPickupIl_ReplacesEachSiteWithAStackCompatibleShim()
        {
            foreach (bool drop in new[] { true, false })
            {
                MethodInfo m = EditorMethod(drop
                    ? EvaConstructionInputInjection.DropPartInputName
                    : EvaConstructionInputInjection.PickupPartInputName);
                EvaIlSite[] sites = drop
                    ? TestCommandEvaConstructionSwap.DropPartInputSites
                    : TestCommandEvaConstructionSwap.PickupPartInputSites;
                List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(m);
                var originals = original.Select(i => new KeyValuePair<OpCode, object>(i.opcode, i.operand)).ToList();
                List<CodeInstruction> swapped = EvaConstructionInputInjection.Swap(
                    original.Select(i => i.Clone()).ToList(), sites).ToList();
                Assert.Equal(originals.Count, swapped.Count);

                int replaced = 0;
                for (int i = 0; i < swapped.Count; i++)
                {
                    EvaIlSite? hit = null;
                    foreach (EvaIlSite s in sites)
                        if (TestCommandEvaConstruction.MatchesSite(originals[i].Key, originals[i].Value, s)) hit = s;
                    if (hit == null)
                    {
                        Assert.Equal(originals[i].Key, swapped[i].opcode);
                        continue;
                    }
                    replaced++;
                    MethodInfo shim = EvaConstructionInputInjection.ShimFor(hit.Value.Name);
                    Assert.NotNull(shim);
                    Assert.True(shim.IsStatic && shim.IsPublic);
                    Assert.Equal(OpCodes.Call, swapped[i].opcode);
                    Assert.Same(shim, swapped[i].operand);

                    MemberInfo read = (MemberInfo)originals[i].Value;
                    var expectedParams = new List<Type>();
                    Type pushed;
                    if (read is FieldInfo f)
                    {
                        if (!f.IsStatic) expectedParams.Add(f.DeclaringType);
                        pushed = f.FieldType;
                    }
                    else
                    {
                        var mi = (MethodInfo)read;
                        if (!mi.IsStatic) expectedParams.Add(mi.DeclaringType);
                        expectedParams.AddRange(mi.GetParameters().Select(p => p.ParameterType));
                        pushed = mi.ReturnType;
                    }
                    Assert.Equal(expectedParams, shim.GetParameters().Select(p => p.ParameterType).ToList());
                    Assert.Equal(pushed, shim.ReturnType);
                }
                Assert.Equal(sites.Length, replaced);
            }
        }

        // ---------------------------------------------------------------- stock member pins

        [Fact]
        public void StockMembers_TheSwapReachesResolve()
        {
            Assert.Null(EvaConstructionInputInjection.MissingSwapMembers());

            Type editor = typeof(EVAConstructionModeEditor);
            Assert.Equal(typeof(bool), AccessTools.Field(editor, "isPlacementValid").FieldType);
            Assert.Empty(AccessTools.Method(editor, "DropPartInput").GetParameters());
            Assert.Empty(AccessTools.Method(editor, "PickupPartInput").GetParameters());
            Assert.NotNull(AccessTools.Method(editor, "PickupPart"));
            Assert.NotNull(AccessTools.Method(editor, "DropAttachablePart"));

            FieldInfo hovered = typeof(Mouse).GetField("HoveredPart", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(hovered);
            Assert.Equal(typeof(Part), hovered.FieldType);
            Assert.False(hovered.IsInitOnly);

            Assert.NotNull(typeof(AttachRules).GetField("srfAttach"));
            Assert.NotNull(typeof(AttachRules).GetField("allowSrfAttach"));
            Assert.NotNull(typeof(AttachRules).GetField("allowStack"));
            Assert.True(Enum.IsDefined(typeof(VesselType), "Debris"));
            Assert.True(Enum.IsDefined(typeof(VesselType), "DroppedPart"));
        }

        [Fact]
        public void KeyUpShim_TakesAndReturnsWhatTheReadDid()
        {
            MethodInfo shim = EvaConstructionInputInjection.ShimFor(TestCommandEvaConstructionSwap.KeyUpSite.Name);
            Assert.NotNull(shim);
            Assert.Equal("KeyUpShim", shim.Name);
            Assert.Equal(new[] { typeof(KeyCode) }, shim.GetParameters().Select(p => p.ParameterType).ToArray());
            Assert.Equal(typeof(bool), shim.ReturnType);
        }
    }
}
