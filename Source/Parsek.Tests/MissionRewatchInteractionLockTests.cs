using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch's interaction lock (docs/dev/design-mission-rewatch.md 15; owner rulings
    /// 2026-12-10 D1, D5, items 8 and 9B): no real vessel can be touched in the visit's flight
    /// (no part menu, no crew hatch, no action group or RCS key), and a refused click is silent
    /// for the player and logged.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchInteractionLockTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private double clock = 1000.0;

        public MissionRewatchInteractionLockTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            ParsekLog.ClockOverrideForTesting = () => clock;
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
        }

        // ------------------------------------------------------------------ the predicate

        // catches: the lock missing a state whose scene is the visit's flight (a part menu open
        // during the entry or the end countdown), or held outside it (the held Restoring after a
        // failed restore spans the main menu and later scenes).
        [Fact]
        public void BlocksVesselInteraction_ExactlyTheVisitFlightStates()
        {
            var expected = new HashSet<RewatchState> { RewatchState.Entering, RewatchState.Watching, RewatchState.Ending };
            foreach (RewatchState s in Enum.GetValues(typeof(RewatchState)).Cast<RewatchState>())
            {
                Assert.Equal(expected.Contains(s), RewatchDecisions.BlocksVesselInteraction(s));
                Assert.Equal(RewatchDecisions.IsInVisitFlight(s), RewatchDecisions.BlocksVesselInteraction(s));
            }
        }

        [Theory]
        [InlineData((int)RewatchState.Idle, false)]
        [InlineData((int)RewatchState.Preparing, false)]
        [InlineData((int)RewatchState.Rewinding, false)]
        [InlineData((int)RewatchState.Entering, true)]
        [InlineData((int)RewatchState.Watching, true)]
        [InlineData((int)RewatchState.Ending, true)]
        [InlineData((int)RewatchState.Restoring, false)]
        [InlineData((int)RewatchState.Returning, false)]
        public void BlocksVesselInteraction_TruthTable(int state, bool expected)
        {
            Assert.Equal(expected, RewatchDecisions.BlocksVesselInteraction((RewatchState)state));
        }

        // ------------------------------------------------------------------ the hook

        // catches: the session never installing the hook (the patches read false and every part
        // menu opens in the visit), or the hook reading a stale state.
        [Fact]
        public void Hook_InstalledByTheSession_FollowsTheState()
        {
            Assert.NotNull(RewatchHooks.BlocksVesselInteraction);
            Assert.False(RewatchHooks.CallBlocksVesselInteraction());
            Assert.False(RewatchInteractionGate.Blocks());
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.True(RewatchHooks.CallBlocksVesselInteraction());
            Assert.True(RewatchInteractionGate.Blocks());
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            Assert.True(RewatchHooks.CallBlocksVesselInteraction());
            RewatchSession.SetStateForTesting(RewatchState.Returning, "t1", "r1");
            Assert.False(RewatchHooks.CallBlocksVesselInteraction());
        }

        // catches: the end countdown releasing the lock (Ending is still the visit's flight).
        [Fact]
        public void Hook_StaysOnThroughTheEndCountdown()
        {
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.EndingWarpLockForTesting = on => { };
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallLeave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.True(RewatchHooks.CallBlocksVesselInteraction());
        }

        // catches: a cleared or never-installed hook blocking every part menu in a normal game.
        [Fact]
        public void Hook_Uninstalled_BlocksNothing()
        {
            RewatchHooks.InstallInteraction(null);
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.False(RewatchHooks.CallBlocksVesselInteraction());
            Assert.False(RewatchInteractionGate.Blocks());
            RewatchSession.InstallHooks();
            Assert.True(RewatchHooks.CallBlocksVesselInteraction());
        }

        [Fact]
        public void Wiring_InstallHooksInstallsTheInteractionLock()
        {
            string src = SourceScanText.StripCommentsAndMaskLiterals(ReadSource("Controllers", "RewatchSession.cs"));
            int install = src.IndexOf("internal static void InstallHooks()", StringComparison.Ordinal);
            int call = src.IndexOf("RewatchHooks.InstallInteraction(() => RewatchDecisions.BlocksVesselInteraction(state));",
                install, StringComparison.Ordinal);
            int end = src.IndexOf("InstallJumpHooks();", install, StringComparison.Ordinal);
            Assert.True(install > 0 && call > install && call < end, "InstallHooks installs the interaction lock");
        }

        // ------------------------------------------------------------------ the patches' decisions

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void SelectPart_SkippedOnlyForAPartInTheVisit(bool blocks, bool partIsNull, bool expected)
        {
            Assert.Equal(expected, RewatchInteractionGate.ShouldSkipSelectPart(blocks, partIsNull));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void CrewHatch_DialogAndFrameSkippedInTheVisit(bool blocks, bool expected)
        {
            Assert.Equal(expected, RewatchInteractionGate.ShouldSkipCrewDialog(blocks));
            Assert.Equal(expected, RewatchInteractionGate.ShouldSkipHatchFrame(blocks));
        }

        // catches: a refused click posting a screen message (owner ruling D5: silent), a line with
        // no part identity, or a line per frame instead of one per part.
        [Fact]
        public void RefusedClick_LogsOneLinePerPartAndSurface_NoScreenMessage()
        {
            RewatchInteractionGate.LogRefused(RewatchInteractionGate.SurfacePartMenu, 4242u, "mk1pod.v2", 77u, "Lander");
            RewatchInteractionGate.LogRefused(RewatchInteractionGate.SurfacePartMenu, 4242u, "mk1pod.v2", 77u, "Lander");
            RewatchInteractionGate.LogRefused(RewatchInteractionGate.SurfaceCrewHatch, 4242u, "mk1pod.v2", 77u, "Lander");
            RewatchInteractionGate.LogRefused(RewatchInteractionGate.SurfacePartMenu, 4243u, null, 0u, null);
            List<string> refused = logLines.Where(l => l.Contains("[Rewatch]") && l.Contains("Interaction refused")).ToList();
            Assert.Equal(3, refused.Count);
            Assert.Contains(refused, l => l.Contains(
                "Interaction refused surface=part-menu part=mk1pod.v2 pid=4242 vessel=\"Lander\" vesselPid=77: "
                + "real vessels cannot be touched in a rewatch"));
            Assert.Contains(refused, l => l.Contains("surface=crew-hatch part=mk1pod.v2 pid=4242"));
            Assert.Contains(refused, l => l.Contains("surface=part-menu part=(unknown) pid=4243 vessel=\"(none)\" vesselPid=0"));
            Assert.Empty(screenMessages);
            clock += 6.0;
            RewatchInteractionGate.LogRefused(RewatchInteractionGate.SurfacePartMenu, 4242u, "mk1pod.v2", 77u, "Lander");
            Assert.Equal(4, logLines.Count(l => l.Contains("Interaction refused")));
        }

        [Fact]
        public void RefusedClick_RateKeyIsPerSurfaceAndPart()
        {
            Assert.Equal("interaction-refused-part-menu-12", RewatchDecisions.InteractionRefusedRateKey("part-menu", 12u));
            Assert.NotEqual(RewatchDecisions.InteractionRefusedRateKey("part-menu", 12u),
                RewatchDecisions.InteractionRefusedRateKey("crew-hatch", 12u));
        }

        // ------------------------------------------------------------------ the mask

        // catches: action group keys or RCS left live in the visit, or the far watch outside a
        // rewatch locking them (the regular far watch is out of scope).
        [Fact]
        public void InputLock_RewatchAddsGroupsAndRcs_FarWatchDoesNot()
        {
            ControlTypes rewatch = FarWatchController.InputLockMaskFor(true);
            ControlTypes far = FarWatchController.InputLockMaskFor(false);
            Assert.Equal(FarWatchController.InputLockMask, far);
            Assert.Equal(FarWatchController.InputLockMask, rewatch & FarWatchController.InputLockMask);
            foreach (ControlTypes bit in new[] { ControlTypes.SAS, ControlTypes.GROUPS_ALL,
                ControlTypes.CUSTOM_ACTION_GROUPS, ControlTypes.RCS })
            {
                Assert.Equal(bit, rewatch & bit);
                Assert.Equal((ControlTypes)0, far & bit);
            }
            Assert.Equal(FarWatchController.InputLockMask | ControlTypes.SAS | ControlTypes.GROUPS_ALL
                | ControlTypes.CUSTOM_ACTION_GROUPS | ControlTypes.RCS, rewatch);
        }

        // ------------------------------------------------------------------ the stock targets

        // catches: a patch naming a stock member that is not there (Harmony would fail the class
        // at startup and the lock would silently be off).
        [Fact]
        public void StockTargets_ExistWithTheirSignatures()
        {
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(UIPartActionController), "SelectPart",
                new[] { typeof(Part), typeof(bool), typeof(bool) }));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(UIPartActionController), "SpawnPartActionWindow",
                new[] { typeof(Part) }));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(UIPartActionController), "ItemListContains",
                new[] { typeof(Part), typeof(bool) }));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(UIPartActionController), "Deselect", new[] { typeof(bool) }));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(CrewHatchController), "SpawnCrewDialog",
                new[] { typeof(Part), typeof(bool), typeof(bool) }));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(CrewHatchController), "LateUpdate", Type.EmptyTypes));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(CrewHatchController), "DespawnUIs", Type.EmptyTypes));
        }

        [Fact]
        public void Wiring_ThePatchesCarryTheGateAndAskTheHook()
        {
            string src = ReadSource("Patches", "RewatchInteractionPatches.cs");
            Assert.Contains("[HarmonyPatch(typeof(UIPartActionController), \"SelectPart\",", src);
            Assert.Contains("[HarmonyPatch(typeof(CrewHatchController), nameof(CrewHatchController.SpawnCrewDialog),", src);
            Assert.Contains("[HarmonyPatch(typeof(CrewHatchController), \"LateUpdate\")]", src);
            foreach (string patch in new[] { "RewatchPartMenuBlockPatch", "RewatchCrewHatchDialogBlockPatch",
                "RewatchCrewHatchHoverBlockPatch" })
                Assert.Contains("ParsekGameModeGate.CheckInert(\"" + patch + ".Prefix\")) return true;", src);
            Assert.Contains("return RewatchHooks.CallBlocksVesselInteraction();", src);
            Assert.DoesNotContain("ScreenMessage", SourceScanText.StripCommentsAndMaskLiterals(src));
        }

        // catches: a part menu opened before the drone adoption left standing in the visit.
        [Fact]
        public void Wiring_TheAdoptionClosesOpenPartMenusOnce()
        {
            string src = ReadSource("Controllers", "FarWatchController.Rewatch.cs");
            int adopt = src.IndexOf("internal bool AdoptRewatchDrone(", StringComparison.Ordinal);
            int call = src.IndexOf("CloseOpenPartMenusForRewatch(\"rewatch-adopt\");", adopt, StringComparison.Ordinal);
            int next = src.IndexOf("private bool UpdateRewatchFollowingEntry()", adopt, StringComparison.Ordinal);
            Assert.True(adopt > 0 && call > adopt && call < next, "AdoptRewatchDrone closes the open part menus");
            int helper = src.IndexOf("private static void CloseOpenPartMenusForRewatch(string why)", StringComparison.Ordinal);
            Assert.True(helper > 0);
            string before = src.Substring(Math.Max(0, helper - 200), 200);
            Assert.Contains("MethodImplOptions.NoInlining", before);
            Assert.Contains("upac.Deselect(true);", src);
        }

        // ------------------------------------------------------------------ the seam probe

        [Theory]
        [InlineData("part-menu-blocked", null, null)]
        [InlineData("part-menu-blocked", "123", "arg-unread")]
        [InlineData("partmenublocked", null, "check-invalid")]
        public void ProbeGrammar_PartMenuBlocked(string check, string target, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.TryParseArgs("probe", null, check, target,
                out TestCommandRewatch.Args args));
            if (expected == null)
            {
                Assert.Equal(RewatchProbeCheck.PartMenuBlocked, args.Check);
                Assert.False(TestCommandRewatch.CheckNeedsTarget(args.Check));
            }
        }

        [Theory]
        [InlineData(true, false, false, "on", "true")]
        [InlineData(false, false, true, "off", "false")]
        [InlineData(true, true, true, "on", "false")]
        public void ProbePayload_NamesThePartAndWhetherAMenuWasListed(bool lockOn, bool before, bool after,
            string lockToken, string blocked)
        {
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("check", RewatchProbeCheck.PartMenuBlocked.ToString()),
            };
            TestCommandRewatch.AddPartMenuPayload(payload, 2774188063u, 4242u, "Mk1 pod", lockOn, before, after);
            Assert.Equal("check=PartMenuBlocked vesselPid=2774188063 partPid=4242 part=Mk1_pod lock=" + lockToken
                + " listedBefore=" + (before ? "true" : "false") + " listedAfter=" + (after ? "true" : "false")
                + " blocked=" + blocked, TestCommandRewatch.FormatPayload(payload));
        }

        [Fact]
        public void ProbeRefusal_NoRealVesselReason()
        {
            Assert.Equal("no-real-vessel", TestCommandRewatch.NoRealVesselReason);
        }

        private static string ReadSource(params string[] parts)
        {
            var all = new List<string> { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek" };
            all.AddRange(parts);
            return File.ReadAllText(Path.GetFullPath(Path.Combine(all.ToArray())));
        }
    }
}
