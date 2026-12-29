using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit tests for the pre-transition merge confirmation gate
    /// (<see cref="SceneExitInterceptor"/>) covering:
    ///
    /// <list type="bullet">
    ///   <item>The pure <see cref="SceneExitInterceptor.ShouldShowDialogBeforeSceneChange"/> decision matrix.</item>
    ///   <item>The <see cref="SceneExitInterceptor.s_AllowNextLoadScene"/> + destination-match watchdog.</item>
    ///   <item>The finalized-pending-tree <see cref="HighLogic_LoadScene_Patch.Prefix"/> branch via the dialog test seam.</item>
    ///   <item>The <see cref="SceneExitInterceptor.SafeWritePersistent"/> save-failure-on-MAINMENU hard-block contract via the test seam.</item>
    /// </list>
    ///
    /// <para>The production <see cref="MergeDialog.ShowTreeDialog"/> PopupDialog
    /// spawn and the live-active-tree wrapper
    /// <c>ShouldShowDialogBeforeSceneChangeLive</c> all touch
    /// <see cref="FlightGlobals"/> / <see cref="HighLogic"/> singletons
    /// that are unavailable in xUnit. Those layers are exercised via the
    /// in-game test runner (RuntimeTests).</para>
    /// </summary>
    [Collection("Sequential")]
    public class SceneExitInterceptorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public SceneExitInterceptorTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            SceneExitInterceptor.ResetTestOverrides();
        }

        public void Dispose()
        {
            SceneExitInterceptor.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetCachedAutoMergeForTesting(false);
        }

        // ---------- Decision helper matrix ------------------------------

        private static RecordingTree MakePendingTree(
            string treeId,
            TerminalState terminalState)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Pending Tree",
                RootRecordingId = "root",
                ActiveRecordingId = "root"
            };
            tree.Recordings["root"] = new Recording
            {
                RecordingId = "root",
                TreeId = treeId,
                VesselName = "Pending Root",
                TerminalStateValue = terminalState
            };
            return tree;
        }

        [Fact]
        public void Decision_NoActiveTree_ReturnsNone()
        {
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.SPACECENTER,
                hasActiveTree: false,
                reFlyActive: false,
                isAutoMerge: false);
            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void Decision_PendingFinalizedTree_AutoMergeOff_ReturnsRegularMerge()
        {
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChangeForPendingTree(
                GameScenes.SPACECENTER,
                hasFinalizedPendingTree: true,
                reFlyActive: false,
                isAutoMerge: false);
            Assert.Equal(SceneExitInterceptor.DialogVariant.RegularMerge, v);
        }

        [Fact]
        public void Decision_PendingFinalizedTree_ReFlyActive_ReturnsReFlyAttempt()
        {
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChangeForPendingTree(
                GameScenes.TRACKSTATION,
                hasFinalizedPendingTree: true,
                reFlyActive: true,
                isAutoMerge: true);
            Assert.Equal(SceneExitInterceptor.DialogVariant.ReFlyAttempt, v);
        }

        [Fact]
        public void Decision_PendingNotFinalized_ReturnsNone()
        {
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChangeForPendingTree(
                GameScenes.SPACECENTER,
                hasFinalizedPendingTree: false,
                reFlyActive: false,
                isAutoMerge: false);
            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void LivePendingTreeDecision_FinalizedLandedPendingTree_AutoMergeOn_ReturnsNone()
        {
            // #88 folded: a finalized landed pending tree under autoMerge now
            // commits silently (full fidelity) instead of surfacing an approval
            // dialog. See docs/dev/done/plans/silent-full-fidelity-autocommit.md.
            ParsekScenario.SetCachedAutoMergeForTesting(true);
            PendingTreeSlot.StashPendingTree(
                MakePendingTree("pending_landed", TerminalState.Landed),
                PendingTreeState.Finalized);

            var v = SceneExitInterceptor.ShouldShowPendingTreeDialogBeforeSceneChangeLive(
                GameScenes.SPACECENTER);

            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void LivePendingTreeDecision_LimboPendingTree_ReturnsNone()
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_pending_limbo"
                }
            });
            PendingTreeSlot.StashPendingTree(
                MakePendingTree("pending_limbo", TerminalState.Destroyed),
                PendingTreeState.Limbo);

            var v = SceneExitInterceptor.ShouldShowPendingTreeDialogBeforeSceneChangeLive(
                GameScenes.TRACKSTATION);

            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void Prefix_NoActiveTree_FinalizedPending_InvokesShowDialogForTesting()
        {
            GameScenes priorScene = HighLogic.LoadedScene;
            GameScenes? capturedScene = null;
            SceneExitInterceptor.DialogVariant? capturedVariant = null;
            SceneExitInterceptor.ShowDialogForTesting = (scene, variant) =>
            {
                capturedScene = scene;
                capturedVariant = variant;
            };
            PendingTreeSlot.StashPendingTree(
                MakePendingTree("pending_prefix", TerminalState.Destroyed),
                PendingTreeState.Finalized);

            try
            {
                HighLogic.LoadedScene = GameScenes.FLIGHT;

                bool allowStockLoad = HighLogic_LoadScene_Patch.Prefix(
                    GameScenes.SPACECENTER);

                Assert.False(allowStockLoad);
                Assert.Equal(GameScenes.SPACECENTER, capturedScene);
                Assert.Equal(
                    SceneExitInterceptor.DialogVariant.RegularMerge,
                    capturedVariant);
            }
            finally
            {
                HighLogic.LoadedScene = priorScene;
            }
        }

        [Fact]
        public void Decision_NoActiveTree_NoSwitchSegment_ReturnsNone()
        {
            // Fails if: the switch-segment seam mistakenly triggers a dialog
            // when no session is armed AND no live active tree exists. The
            // gate must remain DialogVariant.None in that case.
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.SPACECENTER,
                hasActiveTree: false,
                reFlyActive: false,
                switchSegmentActive: false,
                isAutoMerge: false);
            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void Decision_NoActiveTree_SwitchSegmentActive_ReturnsRegularMerge()
        {
            // Fails if: a torn-down active tree (vessel destroyed
            // mid-segment, rapid-switch race) with an armed
            // SwitchSegmentSession is silently passed through without a
            // dialog. This is the Bug C minimal seam from the post-#876
            // playtest 2026-05-17: the dialog must fire so the player can
            // Merge or Discard the segment before the scene exits.
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.SPACECENTER,
                hasActiveTree: false,
                reFlyActive: false,
                switchSegmentActive: true,
                isAutoMerge: false);
            Assert.Equal(SceneExitInterceptor.DialogVariant.RegularMerge, v);
        }

        [Fact]
        public void TryResolveSessionTreeForDialog_NullSession_ReturnsNull()
        {
            // Fails if: the helper crashes or returns a tree for a null
            // session input. Defensive null-check is required so the
            // Prefix can safely call it from the no-active-tree fallback.
            var tree = SceneExitInterceptor.TryResolveSessionTreeForDialog(null);
            Assert.Null(tree);
        }

        [Fact]
        public void TryResolveSessionTreeForDialog_EmptyTreeId_ReturnsNull()
        {
            // Fails if: the helper resolves a tree for a session with no
            // TreeId (degenerate state). Caller must Warn-log and fall
            // back to the regular pending-tree path.
            var session = new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                TreeId = null,
            };
            var tree = SceneExitInterceptor.TryResolveSessionTreeForDialog(session);
            Assert.Null(tree);
        }

        [Fact]
        public void TryResolveSessionTreeForDialog_MatchesPendingTree_Returns()
        {
            // Fails if: the helper does not return the pending tree when
            // the session's TreeId matches PendingTreeSlot.PendingTree.
            // This is the common case for a session whose live recorder
            // was torn down mid-segment.
            const string treeId = "session_tree_pending";
            PendingTreeSlot.StashPendingTree(
                MakePendingTree(treeId, TerminalState.Orbiting),
                PendingTreeState.Finalized);

            var session = new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                TreeId = treeId,
            };
            var tree = SceneExitInterceptor.TryResolveSessionTreeForDialog(session);
            Assert.NotNull(tree);
            Assert.Equal(treeId, tree.Id);
        }

        [Fact]
        public void SceneExitInterceptor_SessionTreeResolvedFromCommitted_RefusesDialogSpawn()
        {
            // M1 (PR #876 round-5 review): source-text gate. Fails if: the
            // Bug-C path is allowed to spawn a pre-switch dialog for a
            // committed-tree-resolved session, where Merge would silently
            // no-op via the merge-commit-tree-mismatch guard. The pre-switch
            // dialog body returns false before LockInput in that case and
            // logs `bug-c-dialog-refused-session-tree-in-committed-slot`.
            string projectRoot = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", ".."));
            string mergeDialogPath = System.IO.Path.Combine(
                projectRoot, "Source", "Parsek", "Rewind", "MergeDialog.cs");
            string source = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadText(mergeDialogPath));

            // The committed-slot guard must exist verbatim.
            Assert.Contains(
                "bug-c-dialog-refused-session-tree-in-committed-slot", source);
            // And it must short-circuit BEFORE LockInput / popup spawn.
            var refuseRegex = new System.Text.RegularExpressions.Regex(
                @"TreeSlotSource\.Committed[\s\S]{0,400}?bug-c-dialog-refused-session-tree-in-committed-slot[\s\S]{0,800}?return false",
                System.Text.RegularExpressions.RegexOptions.Multiline);
            Assert.Matches(refuseRegex, source);
        }

        [Fact]
        public void Decision_AutoMergeOff_AnyDest_ReturnsRegularMerge()
        {
            foreach (var dest in new[]
                     {
                         GameScenes.SPACECENTER,
                         GameScenes.TRACKSTATION,
                         GameScenes.MAINMENU,
                         GameScenes.EDITOR,
                     })
            {
                var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                    dest,
                    hasActiveTree: true,
                    reFlyActive: false,
                    isAutoMerge: false);
                Assert.Equal(SceneExitInterceptor.DialogVariant.RegularMerge, v);
            }
        }

        [Fact]
        public void Decision_AutoMergeOn_KscExit_ReturnsNone_88Folded()
        {
            // #88 folded: under autoMerge a KSC exit now commits silently with
            // full fidelity, so no approval dialog — landed/splashed no longer
            // forces one. See docs/dev/done/plans/silent-full-fidelity-autocommit.md.
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.SPACECENTER,
                hasActiveTree: true,
                reFlyActive: false,
                isAutoMerge: true);
            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void Decision_AutoMergeOn_TsExit_ReturnsNone_88Folded()
        {
            // #88 folded: Tracking Station exit under autoMerge commits silently.
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.TRACKSTATION,
                hasActiveTree: true,
                reFlyActive: false,
                isAutoMerge: true);
            Assert.Equal(SceneExitInterceptor.DialogVariant.None, v);
        }

        [Fact]
        public void Decision_AutoMergeOn_MainMenu_AlwaysReturnsRegularMerge()
        {
            // Behaviour change: previously force-auto-merged silently. New
            // pre-transition path always shows the dialog so player can
            // choose to keep or discard before the game unloads.
            var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                GameScenes.MAINMENU,
                hasActiveTree: true,
                reFlyActive: false,
                isAutoMerge: true);
            Assert.Equal(SceneExitInterceptor.DialogVariant.RegularMerge, v);
        }

        [Fact]
        public void Decision_ReFlyActive_ReturnsReFlyAttempt_AnyAutoMerge()
        {
            foreach (bool autoMerge in new[] { true, false })
            {
                var v = SceneExitInterceptor.ShouldShowDialogBeforeSceneChange(
                    GameScenes.SPACECENTER,
                    hasActiveTree: true,
                    reFlyActive: true,
                    isAutoMerge: autoMerge);
                Assert.Equal(SceneExitInterceptor.DialogVariant.ReFlyAttempt, v);
            }
        }

        // ---------- Token-bypass watchdog -------------------------------

        [Fact]
        public void Token_NotArmed_DefaultIsLOADING()
        {
            // ResetTestOverrides clears to LOADING sentinel.
            Assert.False(SceneExitInterceptor.s_AllowNextLoadScene);
            Assert.Equal(GameScenes.LOADING, SceneExitInterceptor.s_AllowNextLoadSceneDestination);
        }

        [Fact]
        public void BuildPostChoice_NotArmedUntilInvoked()
        {
            // Stub the save call so we don't touch GamePersistence.
            SceneExitInterceptor.SafeWritePersistentForTesting = _ => true;

            var postChoice = SceneExitInterceptor.BuildPostChoice(GameScenes.SPACECENTER);
            Assert.NotNull(postChoice);

            // Building the closure must not arm the token: it is armed inside the
            // body, immediately before the scene load. The body itself is driven by
            // RunPostChoice_* below (the closure calls HighLogic.LoadScene, which is
            // unavailable in xUnit).
            Assert.False(SceneExitInterceptor.s_AllowNextLoadScene);
            Assert.Equal(GameScenes.LOADING, SceneExitInterceptor.s_AllowNextLoadSceneDestination);
        }

        [Fact]
        public void RunPostChoice_ArmsTokenWithDestinationThenLoadsScene()
        {
            // The closure body with the scene load injected: the token, its
            // destination and the re-entered load are all observable here.
            SceneExitInterceptor.SafeWritePersistentForTesting = _ => true;
            var loaded = new List<GameScenes>();
            bool tokenArmedAtLoad = false;
            GameScenes destAtLoad = GameScenes.LOADING;

            SceneExitInterceptor.RunPostChoice(GameScenes.SPACECENTER, dest =>
            {
                // Read the token INSIDE the load: the prefix that consumes it runs
                // from exactly here, so arming it after the load would not help.
                tokenArmedAtLoad = SceneExitInterceptor.s_AllowNextLoadScene;
                destAtLoad = SceneExitInterceptor.s_AllowNextLoadSceneDestination;
                loaded.Add(dest);
            });

            Assert.True(tokenArmedAtLoad);
            Assert.Equal(GameScenes.SPACECENTER, destAtLoad);
            Assert.Equal(new[] { GameScenes.SPACECENTER }, loaded);
        }

        [Fact]
        public void RunPostChoice_SaveFailed_DoesNotArmTokenAndDoesNotLoad()
        {
            // The persist guard is first: a failed write must leave the token
            // disarmed and the scene where it is.
            SceneExitInterceptor.SafeWritePersistentForTesting = _ => false;
            int loadCalls = 0;

            SceneExitInterceptor.RunPostChoice(GameScenes.SPACECENTER, _ => loadCalls++);

            Assert.Equal(0, loadCalls);
            Assert.False(SceneExitInterceptor.s_AllowNextLoadScene);
            Assert.Equal(GameScenes.LOADING, SceneExitInterceptor.s_AllowNextLoadSceneDestination);
        }

        // ---------- KSP's vessel id tables after a refused exit -----------

        [Theory]
        [InlineData(false, GameScenes.FLIGHT, true)]
        [InlineData(true, GameScenes.FLIGHT, false)]
        [InlineData(false, GameScenes.SPACECENTER, false)]
        [InlineData(false, GameScenes.TRACKSTATION, false)]
        public void IdTables_AreRefilledOnlyWhenALoadOutOfFlightDidNotRun(
            bool loadRan, GameScenes loadedScene, bool expected)
        {
            Assert.Equal(expected, SceneExitInterceptor.ShouldRefillVesselIdTables(loadRan, loadedScene));
        }

        [Fact]
        public void RunPostChoice_RefillsTheIdTablesOnlyWhenTheSaveFailed()
        {
            // The save step clears the tables itself, so a failed one keeps the player in a
            // flight whose tables are empty.
            var refills = new List<string>();
            VesselIdTables.RefillForTesting = refills.Add;

            SceneExitInterceptor.SafeWritePersistentForTesting = _ => true;
            SceneExitInterceptor.RunPostChoice(GameScenes.MAINMENU, _ => { });
            Assert.Empty(refills);

            SceneExitInterceptor.SafeWritePersistentForTesting = _ => false;
            SceneExitInterceptor.RunPostChoice(GameScenes.MAINMENU, _ => { });
            Assert.Equal(new[] { "save-failed" }, refills);
        }

        [Theory]
        [InlineData(true, false, 0)]
        [InlineData(false, false, 1)]
        [InlineData(false, true, 0)]
        public void RunPostChoice_SaveFailed_ClosesThePauseMenuStockLeftOpen(bool saved, bool keyReleased, int closes)
        {
            int closed = 0;
            VesselIdTables.RefillForTesting = _ => { };
            SceneExitInterceptor.SafeWritePersistentForTesting = _ => saved;
            RevertInterceptor.PauseMenuOpenForTesting = () => true;
            RevertInterceptor.PauseKeyReleasedForTesting = () => keyReleased;
            RevertInterceptor.ClosePauseMenuForTesting = () => closed++;
            try
            {
                SceneExitInterceptor.RunPostChoice(GameScenes.MAINMENU, _ => { });
            }
            finally
            {
                RevertInterceptor.ResetTestOverrides();
            }
            Assert.Equal(closes, closed);
        }

        [Fact]
        public void LoadScenePostfix_RefillsAfterARefusedLoadAndNotAfterOneThatRan()
        {
            var refills = new List<string>();
            VesselIdTables.RefillForTesting = refills.Add;
            GameScenes priorScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            try
            {
                HighLogic_LoadScene_Outcome_Patch.Postfix(GameScenes.SPACECENTER, Outcome(ran: true));
                Assert.Empty(refills);

                HighLogic_LoadScene_Outcome_Patch.Postfix(GameScenes.SPACECENTER, Outcome(ran: false));
                Assert.Equal(new[] { "scene-load-refused dest=SPACECENTER" }, refills);
            }
            finally
            {
                HighLogic.LoadedScene = priorScene;
            }
        }

        private static bool Outcome(bool ran)
        {
            HighLogic_LoadScene_Outcome_Patch.Prefix(ran, out bool state);
            return state;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadStandIn(GameScenes scene) { }

        private static bool RefuseSpaceCenter(GameScenes scene) => scene != GameScenes.SPACECENTER;

        // The shipped prefix and postfix under the real Harmony, on a method shaped like LoadScene.
        [Fact]
        public void LoadSceneOutcomePair_UnderHarmony_RefillsAfterARefusedLoadOnly()
        {
            var refills = new List<string>();
            VesselIdTables.RefillForTesting = refills.Add;
            GameScenes priorScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            string id = "parsek.tests.load-outcome." + Guid.NewGuid().ToString("N");
            var harmony = new HarmonyLib.Harmony(id);
            HarmonyLib.HarmonyMethod Patch(Type type, string name, int priority)
                => new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(type, name)) { priority = priority };
            Type pair = typeof(HighLogic_LoadScene_Outcome_Patch);
            // The priority Harmony reads; -1 would read as "not set" and run before the refusal.
            int shipped = ShippedPriority(pair, "Prefix");
            try
            {
                MethodInfo load = HarmonyLib.AccessTools.Method(typeof(SceneExitInterceptorTests), nameof(LoadStandIn));
                harmony.Patch(load, prefix: Patch(pair, "Prefix", shipped),
                    postfix: Patch(pair, "Postfix", shipped));
                harmony.Patch(load, prefix: Patch(typeof(SceneExitInterceptorTests), nameof(RefuseSpaceCenter),
                    HarmonyLib.Priority.Last));

                LoadStandIn(GameScenes.FLIGHT);
                Assert.Empty(refills);

                LoadStandIn(GameScenes.SPACECENTER);
                Assert.Equal(new[] { "scene-load-refused dest=SPACECENTER" }, refills);
            }
            finally
            {
                harmony.UnpatchAll(id);
                HighLogic.LoadedScene = priorScene;
            }
        }

        private static int ShippedPriority(Type patchClass, string method)
            => HarmonyLib.HarmonyMethodExtensions.GetMergedFromMethod(
                HarmonyLib.AccessTools.Method(patchClass, method)).priority;

        // Found in flight 2026-12-29: Seamless holds the return's load after Parsek's gate had
        // already been asked, because the installed Harmony drops a priority set on the class.
        [Fact]
        public void LoadSceneGate_RunsAfterAnotherModsRefusal()
        {
            Assert.Equal(HarmonyLib.Priority.Last, ShippedPriority(typeof(HighLogic_LoadScene_Patch), "Prefix"));
            Assert.Equal(HarmonyLib.Priority.Last - 100,
                ShippedPriority(typeof(HighLogic_LoadScene_Outcome_Patch), "Prefix"));

            string id = "parsek.tests.load-gate." + Guid.NewGuid().ToString("N");
            var harmony = new HarmonyLib.Harmony(id);
            try
            {
                gateAsked = 0;
                harmony.CreateClassProcessor(typeof(GateStandInPatch)).Patch();
                MethodInfo load = HarmonyLib.AccessTools.Method(typeof(SceneExitInterceptorTests), nameof(GateLoadStandIn));
                harmony.Patch(load, prefix: new HarmonyLib.HarmonyMethod(
                    HarmonyLib.AccessTools.Method(typeof(SceneExitInterceptorTests), nameof(RefuseSpaceCenter))));

                GateLoadStandIn(GameScenes.SPACECENTER);
                Assert.Equal(0, gateAsked);

                GateLoadStandIn(GameScenes.FLIGHT);
                Assert.Equal(1, gateAsked);
            }
            finally
            {
                harmony.UnpatchAll(id);
            }
        }

        private static int gateAsked;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GateLoadStandIn(GameScenes scene) { }

        // The gate's own attributes on a stand-in target, applied the way ParsekHarmony applies them.
        [HarmonyLib.HarmonyPatch(typeof(SceneExitInterceptorTests), nameof(GateLoadStandIn))]
        private static class GateStandInPatch
        {
            [HarmonyLib.HarmonyPrefix]
            [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.Last)]
            private static bool Prefix()
            {
                gateAsked++;
                return true;
            }
        }

        // Harmony 2.2.1 applies a priority from the patch method only; on the class it is dropped
        // without a word and the patch runs as Normal.
        [Fact]
        public void NoPatchClass_CarriesItsPriorityOnTheClass()
        {
            string[] bad = typeof(HighLogic_LoadScene_Patch).Assembly.GetTypes()
                .Where(t => t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPriority), false).Length > 0)
                .Select(t => t.FullName).ToArray();
            Assert.Empty(bad);
        }

        // The installed Harmony gives a postfix or finalizer that asks for __runOriginal a constant
        // false (found in flight 2026-12-22: every load into FLIGHT read as refused).
        [Fact]
        public void NoHarmonyPostfixOrFinalizer_ReadsRunOriginal()
        {
            const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int prefixes = 0;
            var bad = new List<string>();
            foreach (Type type in typeof(HighLogic_LoadScene_Patch).Assembly.GetTypes())
                foreach (MethodInfo m in type.GetMethods(all))
                {
                    if (!m.GetParameters().Any(p => p.Name == "__runOriginal")) continue;
                    if (m.Name == "Prefix" || m.GetCustomAttributes(typeof(HarmonyLib.HarmonyPrefix), false).Length > 0) prefixes++;
                    else bad.Add(type.FullName + "." + m.Name);
                }
            Assert.Empty(bad);
            Assert.True(prefixes >= 4, "prefixes that read __runOriginal: " + prefixes);
        }

        // A save that was parsed and not loaded leaves rows with a null vessel, which the refill
        // keeps: the clear has to come first, and a failed clear must not lose the refill.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RebuildVesselIdTables_EmptiesThenRefills(bool clearThrows)
        {
            var table = new DictionaryValueList<uint, string>();
            table.Add(7u, null);
            Assert.False(VesselIdTables.AddIfMissing(table, 7u, "live"));
            var steps = new List<string>();
            VesselIdTables.ClearForTesting = () =>
            {
                steps.Add("clear");
                if (clearThrows) throw new InvalidOperationException("injected");
                table.Clear();
            };
            VesselIdTables.RefillForTesting = why =>
            {
                steps.Add("refill " + why);
                VesselIdTables.AddIfMissing(table, 7u, "live");
            };

            VesselIdTables.Rebuild("probe");

            Assert.Equal(new[] { "clear", "refill probe" }, steps);
            Assert.Equal(clearThrows ? null : "live", table[7u]);
        }

        [Fact]
        public void AddIfMissing_KeepsARowThatIsThereAndSkipsIdZero()
        {
            var table = new DictionaryValueList<uint, string>();
            Assert.True(VesselIdTables.AddIfMissing(table, 7u, "first"));
            Assert.False(VesselIdTables.AddIfMissing(table, 7u, "second"));
            Assert.False(VesselIdTables.AddIfMissing(table, 0u, "none"));
            Assert.Equal(1, table.Count);
            Assert.Equal("first", table[7u]);
        }

        // ---------- SafeWritePersistent test seam -----------------------

        [Fact]
        public void SafeWritePersistent_TestSeam_Success_ReturnsTrue()
        {
            int callCount = 0;
            GameScenes? capturedDest = null;
            SceneExitInterceptor.SafeWritePersistentForTesting = dest =>
            {
                callCount++;
                capturedDest = dest;
                return true;
            };

            bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.MAINMENU);
            Assert.True(result);
            Assert.Equal(1, callCount);
            Assert.Equal(GameScenes.MAINMENU, capturedDest);
        }

        // NAME SCOPE (audit F-recording-tree-042-04): the test seam
        // short-circuits BEFORE the try block, so the MAINMENU-specific
        // hard-block catch (Error log + save-failed popup + false) is never
        // reached here. This cell pins seam passthrough for a MAINMENU
        // destination and nothing more; the hard-block contract has no
        // headless test and needs a failure seam inside the try to get one.
        [Fact]
        public void SafeWritePersistent_TestSeamPassthrough_MainMenuDestination_ReturnsSeamValue()
        {
            GameScenes? capturedDest = null;
            SceneExitInterceptor.SafeWritePersistentForTesting = dest =>
            {
                capturedDest = dest;
                return false;
            };
            bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.MAINMENU);
            Assert.False(result);
            // The destination reaches the seam unchanged - that is the whole
            // observable this cell owns.
            Assert.Equal(GameScenes.MAINMENU, capturedDest);
        }

        [Fact]
        public void SafeWritePersistent_RevertToEditorPending_DoesNotOverwriteStockRevertState()
        {
            // Stock FlightDriver.RevertToPrelaunch writes PreLaunchState to persistent.sfs, then
            // calls LoadScene(EDITOR), and EditorDriver.Start reloads that file. A scene-exit
            // write here (the no-op switch-segment fast path, or the merge dialog's post-choice)
            // would save the flight game over it and undo the revert.
            int saves = 0;
            SceneExitInterceptor.PersistentSaveStepForTesting = _ => saves++;
            try
            {
                RevertDetector.SetPendingForTesting(RevertKind.Prelaunch);

                bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.EDITOR);

                Assert.True(result);
                Assert.Equal(0, saves);
                Assert.Contains(logLines, l => l.Contains("[SceneExit]")
                    && l.Contains("SafeWritePersistent: skipped dest=EDITOR")
                    && l.Contains("stock revert (Prelaunch)"));
                Assert.DoesNotContain(logLines, l => l.Contains("persistent.sfs written"));
            }
            finally
            {
                RevertDetector.ResetForTesting();
            }
        }

        // "written" says whether persistent.sfs now holds the scene being left; the return value
        // is true after a failed save too, for every destination but MAINMENU.
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void SafeWritePersistent_Written_IsTrueOnlyAfterARealWrite(
            bool saveThrows, bool revertPending, bool expectedWritten)
        {
            SceneExitInterceptor.PersistentSaveStepForTesting = _ =>
            {
                if (saveThrows) throw new IOException("save volume is full");
            };
            try
            {
                RevertDetector.SetPendingForTesting(revertPending ? RevertKind.Launch : RevertKind.None);

                Assert.True(SceneExitInterceptor.SafeWritePersistent(GameScenes.SPACECENTER, out bool written));
                Assert.Equal(expectedWritten, written);
            }
            finally
            {
                RevertDetector.ResetForTesting();
            }
        }

        [Fact]
        public void SafeWritePersistent_NoRevertPending_StillWritesForEditor()
        {
            int saves = 0;
            SceneExitInterceptor.PersistentSaveStepForTesting = _ => saves++;
            RevertDetector.ResetForTesting();

            Assert.True(SceneExitInterceptor.SafeWritePersistent(GameScenes.EDITOR));
            Assert.Equal(1, saves);
        }

        [Theory]
        [InlineData(0, GameScenes.EDITOR, false)]
        [InlineData(2, GameScenes.EDITOR, true)]
        [InlineData(1, GameScenes.SPACECENTER, true)]
        [InlineData(2, GameScenes.MAINMENU, false)]
        public void ShouldSkipPersistentWriteForPendingRevert_Table(
            int kind, GameScenes dest, bool expected)
        {
            // kind: 0 None, 1 Launch, 2 Prelaunch (RevertKind is internal).
            Assert.Equal(expected, SceneExitInterceptor.ShouldSkipPersistentWriteForPendingRevert((RevertKind)kind, dest));
        }

        [Fact]
        public void SafeWritePersistent_SaveThrowsOnMainMenu_HardBlocksTransition()
        {
            // Drive the REAL body (not the whole-method seam) with the save step
            // throwing, so the catch runs. MAINMENU is the one destination with no
            // later save before unload, so the only correct answer is to refuse the
            // transition; the whole-method seam cells never enter the try.
            SceneExitInterceptor.PersistentSaveStepForTesting =
                _ => throw new IOException("save volume is full");

            bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.MAINMENU);

            Assert.False(result);
            Assert.Contains(logLines, l =>
                l.Contains("[SceneExit]")
                && l.Contains("SafeWritePersistent threw IOException: save volume is full")
                && l.Contains("dest=MAINMENU")
                && l.Contains("hard-blocking transition"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("persistent.sfs written"));
        }

        [Fact]
        public void SafeWritePersistent_SaveThrowsOnSpaceCenter_ContinuesTransition()
        {
            // Mirror: every other destination still has a save cycle ahead of it, so
            // the same throw is a Warn and the transition proceeds.
            SceneExitInterceptor.PersistentSaveStepForTesting =
                _ => throw new IOException("save volume is full");

            bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.SPACECENTER);

            Assert.True(result);
            Assert.Contains(logLines, l =>
                l.Contains("[SceneExit]")
                && l.Contains("SafeWritePersistent threw IOException: save volume is full")
                && l.Contains("dest=SPACECENTER")
                && l.Contains("continuing transition"));
        }

        [Fact]
        public void SafeWritePersistent_TestSeam_FailureOnKsc_ReturnsFalseFromSeam()
        {
            // The test seam is authoritative: whatever it returns, that's
            // what SafeWritePersistent returns. The MAINMENU-specific
            // hard-block logic lives only in the production path. The
            // seam itself replicates whichever contract the test wants.
            SceneExitInterceptor.SafeWritePersistentForTesting = _ => false;
            bool result = SceneExitInterceptor.SafeWritePersistent(GameScenes.SPACECENTER);
            Assert.False(result);
        }

        // ---------- TryAutoDiscardIdleActiveTree -----------------------

        [Fact]
        public void TryAutoDiscardIdleActiveTree_NullFlight_ReturnsFalse()
        {
            bool result = SceneExitInterceptor.TryAutoDiscardIdleActiveTree(
                GameScenes.SPACECENTER, flight: null);
            Assert.False(result);
        }

        // ---------- S4.1-IDLE-DISCARD: refuse while re-fly live -----------
        //
        // The idle-on-pad fast path used to tear down the live tree without
        // consulting the re-fly session marker - and a live marker is exactly
        // what makes step (4) of the prefix return ReFlyAttempt and therefore
        // what lets control reach the idle path at all. The result was a valid
        // live marker with no tree, no dialog and no conclusion (LoadTimeSweep
        // then validates the marker fine and spares the provisional forever).
        // The guards below now run FIRST in the method, which is
        // production-equivalent (the prefix only reaches step 5 with a live
        // flight holding an active tree) and makes the refusal behavioral -
        // these tests execute the product method, they are not source-text
        // gates.

        // Fails if: the idle-on-pad fast path stops refusing while a re-fly
        // session marker is armed, orphaning the live session by destroying
        // the only tree its conclusion dialog could act on.
        [Fact]
        public void TryAutoDiscardIdleActiveTree_ReFlyMarkerArmed_RefusesAndKeepsMarker()
        {
            const string sessionId = "sess_s41_idle_discard";
            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = sessionId,
                    TreeId = "tree_s41",
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            bool result = SceneExitInterceptor.TryAutoDiscardIdleActiveTree(
                GameScenes.SPACECENTER, flight: null);

            Assert.False(result);
            // Never a live marker with a destroyed tree: the refusal leaves the
            // session armed so the ReFlyAttempt dialog can conclude it.
            Assert.NotNull(scenario.ActiveReFlySessionMarker);
            Assert.Equal(sessionId, scenario.ActiveReFlySessionMarker.SessionId);
            Assert.Contains(logLines,
                l => l.Contains("[SceneExit]")
                    && l.Contains("TryAutoDiscardIdleActiveTree: refusing")
                    && l.Contains("refly-active")
                    && l.Contains(sessionId)
                    && l.Contains("dest=SPACECENTER"));
        }

        // Fails if: the idle-on-pad fast path stops refusing while a merge
        // journal is live, tearing a tree down underneath a staged commit.
        // Mirrors the sibling ParsekFlight.TryEvaluateActiveSwitchSegmentNoOp
        // guard pair (refly-active / merge-journal-active).
        [Fact]
        public void TryAutoDiscardIdleActiveTree_MergeJournalActive_RefusesAndKeepsJournal()
        {
            const string journalId = "journal_s41_idle_discard";
            var scenario = new ParsekScenario
            {
                ActiveMergeJournal = new MergeJournal
                {
                    JournalId = journalId,
                    SessionId = "sess_s41_journal",
                    TreeId = "tree_s41",
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            bool result = SceneExitInterceptor.TryAutoDiscardIdleActiveTree(
                GameScenes.TRACKSTATION, flight: null);

            Assert.False(result);
            Assert.NotNull(scenario.ActiveMergeJournal);
            Assert.Equal(journalId, scenario.ActiveMergeJournal.JournalId);
            Assert.Contains(logLines,
                l => l.Contains("[SceneExit]")
                    && l.Contains("TryAutoDiscardIdleActiveTree: refusing")
                    && l.Contains("merge-journal-active")
                    && l.Contains(journalId)
                    && l.Contains("dest=TRACKSTATION"));
        }

        // Control. Fails if: the new guards fire spuriously with neither a
        // marker nor a journal armed - that would suppress the ordinary
        // idle-on-pad auto-discard the feature exists for. The null-flight
        // early-return still yields false, but with NO refusal line.
        [Fact]
        public void TryAutoDiscardIdleActiveTree_NoReFlyNoJournal_NoRefusalLogged()
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario());

            bool result = SceneExitInterceptor.TryAutoDiscardIdleActiveTree(
                GameScenes.SPACECENTER, flight: null);

            Assert.False(result);
            Assert.DoesNotContain(logLines,
                l => l.Contains("TryAutoDiscardIdleActiveTree: refusing"));
        }

        // ---------- Bug: deferred merge dialog after idle-on-pad exit -----
        //
        // The idle-on-pad scene-exit fast path silently discards the live
        // tree. Before this fix it left an armed switch-segment session
        // persisted in the save (the pre-exit OnSave wrote it before this
        // prefix tore the tree down), so on the next load the orphaned
        // session resurfaced as a deferred merge dialog. The two gates below
        // pin the fix: (a) the shared auto-discard teardown clears the
        // session in-memory; (b) the idle-on-pad prefix branch re-saves so the
        // cleared state is what survives. Neither path can be driven from
        // xUnit (live ParsekFlight + FlightGlobals), so these are source-text
        // gates over the production files.

        private static string ReadProjectSource(params string[] relativeParts)
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", ".."));
            var parts = new List<string> { projectRoot, "Source", "Parsek" };
            parts.AddRange(relativeParts);
            string path = Path.Combine(parts.ToArray());
            Assert.True(File.Exists(path), $"source not found at {path}");
            return SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadText(path));
        }

        // Fails if: AutoDiscardActiveTreeCore stops clearing the armed
        // switch-segment session when it tears down the active tree, letting
        // an orphaned session leak into the save again.
        [Fact]
        public void AutoDiscardActiveTreeCore_ClearsSwitchSegmentSession()
        {
            string source = ReadProjectSource("Controllers/ParsekFlight.cs");

            int coreStart = source.IndexOf("internal void AutoDiscardActiveTreeCore(");
            Assert.True(coreStart > 0, "AutoDiscardActiveTreeCore not found");
            int coreEnd = source.IndexOf("\n        private ", coreStart + 1);
            if (coreEnd < 0)
                coreEnd = Math.Min(coreStart + 6000, source.Length);
            string body = source.Substring(coreStart, coreEnd - coreStart);

            Assert.Matches(new Regex(
                @"ParsekScenario\.Instance\?\.ClearSwitchSegmentSession\(",
                RegexOptions.Multiline),
                body);
        }

        // Fails if: the idle-on-pad prefix branch stops re-saving after the
        // discard. Without the re-save the pre-exit OnSave's persisted session
        // survives and the deferred merge dialog fires on next load.
        [Fact]
        public void LoadScenePrefix_IdleOnPadBranch_ReSavesAfterDiscard()
        {
            string source = ReadProjectSource("Rewind/SceneExitInterceptor.cs");

            // The idle-on-pad branch calls SafeWritePersistent after a true
            // return from TryAutoDiscardIdleActiveTree, and hard-blocks
            // (return false) when that save fails (MAINMENU contract).
            Assert.Matches(new Regex(
                @"TryAutoDiscardIdleActiveTree\(scene, flight\)\)\s*\{[\s\S]{0,1200}?" +
                @"if \(!SceneExitInterceptor\.SafeWritePersistent\(scene\)\)\s*return false;[\s\S]{0,200}?return true;",
                RegexOptions.Multiline),
                source);
        }

        // ---------- BackfillMaxDistanceFromBodyFixedSurfaces --------------------

        [Fact]
        public void BackfillMaxDistanceFromBodyFixedSurfaces_NullRecording_ReturnsCleanly()
        {
            // No exception expected.
            LiveVesselSnapshot.BackfillMaxDistanceFromBodyFixedSurfaces(null);
        }

        [Fact]
        public void BackfillMaxDistanceFromBodyFixedSurfaces_NullTrackSections_ReturnsCleanly()
        {
            var rec = new Recording { RecordingId = "rec-null-ts" };
            rec.TrackSections = null;
            // Should not throw, should not write MaxDistanceFromLaunch.
            LiveVesselSnapshot.BackfillMaxDistanceFromBodyFixedSurfaces(rec);
            Assert.Equal(0.0, rec.MaxDistanceFromLaunch);
        }

        [Fact]
        public void BackfillMaxDistanceFromBodyFixedSurfaces_EmptyTrackSections_LeavesMaxDistanceUntouched()
        {
            var rec = new Recording { RecordingId = "rec-empty-ts" };
            rec.MaxDistanceFromLaunch = 42.5;   // pre-existing value
            LiveVesselSnapshot.BackfillMaxDistanceFromBodyFixedSurfaces(rec);
            // Empty TrackSections list -> no body-fixed sample found -> no
            // write to MaxDistanceFromLaunch (preserves prior value).
            Assert.Equal(42.5, rec.MaxDistanceFromLaunch);
        }

        [Fact]
        public void BackfillMaxDistanceFromBodyFixedSurfaces_AllRelativeSections_LeavesMaxDistanceUntouched()
        {
            var rec = new Recording { RecordingId = "rec-relative-only" };
            rec.MaxDistanceFromLaunch = 99.9;
            rec.TrackSections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    frames = new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { latitude = 1.0, longitude = 2.0, altitude = 3.0, bodyName = "Kerbin" },
                    },
                },
            };
            LiveVesselSnapshot.BackfillMaxDistanceFromBodyFixedSurfaces(rec);
            // Only RELATIVE sections, and their frames are anchor-local metres with
            // no bodyFixedFrames beside them -> no body-fixed sample -> no write.
            Assert.Equal(99.9, rec.MaxDistanceFromLaunch);
        }
    }
}
