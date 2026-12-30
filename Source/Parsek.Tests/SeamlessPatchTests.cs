using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Parsek.Display;
using Parsek.Patches;
using Xunit;

// The members of the mod Seamless 1.4.0.0 that Parsek patches and reads, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing here.
namespace SeamlessShape
{
    internal sealed class Transitions
    {
        internal enum Phase { Idle, Depart, Capture, PendingLoad, Loading, Arrive, ArriveKsc, Reveal }

        internal static Transitions instance;
        internal static bool bypass;
        internal Phase phase = Phase.Idle;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AllowLoadScene(GameScenes scene) => bypass || scene == GameScenes.LOADING;
        internal static bool TakeOverSwitch(Vessel target, bool force) => force && target != null;
    }

    internal sealed class OtherTransitions
    {
        internal static bool AllowLoadScene(string scene) => scene == null;
        internal static void TakeOverSwitch(Vessel target, bool force) { }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// The scene loads that cannot wait for Seamless's camera move (todo SEAMLESS-HELD-SCENE-LOADS):
    /// which loads go through at once, and that the mod keeps the others.
    /// </summary>
    [Collection("Sequential")]
    public class SeamlessPatchTests : IDisposable
    {
        private static readonly Type Mod = typeof(SeamlessShape.Transitions);

        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes priorScene = HighLogic.LoadedScene;
        private int frame = 100;

        public SeamlessPatchTests()
        {
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindContext.ResetForTesting();
            RewatchSession.ResetForTesting();
            SceneExitInterceptor.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekScenario.SetCachedAutoMergeForTesting(true);
            NoSaveSceneExit.FrameForTesting = () => frame;
            Seamless.ResetForTesting();
            Seamless.FrameForTesting = () => frame;
            MapPictureHold.ResetForTesting();
            SeamlessShape.Transitions.instance = new SeamlessShape.Transitions();
            SeamlessShape.Transitions.bypass = false;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = priorScene;
            SeamlessShape.Transitions.instance = null;
            Seamless.ResetForTesting();
            MapPictureHold.ResetForTesting();
            RewindInvokeContext.Pending = false;
            SceneExitInterceptor.ResetTestOverrides();
            RewatchSession.ResetForTesting();
            RewindContext.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>True when the load goes through at once instead of being put to the mod.</summary>
        private bool GoesThrough(GameScenes scene)
        {
            bool result = false;
            bool modDecides = Seamless.LetTheModDecide(scene, Mod, ref result);
            Assert.Equal(!modDecides, result);
            return !modDecides;
        }

        private static void StashFinishedTree(string id)
        {
            var tree = new RecordingTree { Id = id, TreeName = "Tree " + id, RootRecordingId = id + "_root" };
            var rec = new Recording { RecordingId = id + "_root", TreeId = id, VesselName = "Ship" };
            rec.Points.Add(new TrajectoryPoint { ut = 10, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 20, bodyName = "Kerbin" });
            tree.Recordings[rec.RecordingId] = rec;
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Finalized);
        }

        private static void ArmReFly()
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "sess", TreeId = "pend" },
            });
        }

        [Theory]
        [InlineData(GameScenes.SPACECENTER)]
        [InlineData(GameScenes.TRACKSTATION)]
        [InlineData(GameScenes.EDITOR)]
        [InlineData(GameScenes.MAINMENU)]
        [InlineData(GameScenes.FLIGHT)]
        public void AnOrdinaryLoad_StaysWithTheMod(GameScenes scene)
        {
            StashFinishedTree("pend");
            Assert.False(GoesThrough(scene));
            Assert.DoesNotContain(logLines, l => l.Contains("[Seamless]"));
        }

        // catches: the question after a Re-Fly standing behind the mod's frozen picture, and the
        // answered load being held with the recording already merged and the ship still there.
        [Theory]
        [InlineData(GameScenes.SPACECENTER)]
        [InlineData(GameScenes.TRACKSTATION)]
        [InlineData(GameScenes.EDITOR)]
        [InlineData(GameScenes.MAINMENU)]
        public void AReFlyExit_IsAskedAtOnce_AndSoIsItsAnsweredLoad(GameScenes scene)
        {
            ArmReFly();
            StashFinishedTree("pend");
            Assert.True(GoesThrough(scene));
            Assert.Contains(logLines, l => l.Contains("[INFO][Seamless]") && l.Contains("dest=" + scene)
                && l.Contains("reason=merge-question"));

            ParsekScenario.ResetInstanceForTesting();
            PendingTreeSlot.PopPendingTree();
            Assert.False(GoesThrough(scene));
            SceneExitInterceptor.s_AllowNextLoadScene = true;
            SceneExitInterceptor.s_AllowNextLoadSceneDestination = scene;
            Assert.True(GoesThrough(scene));
            Assert.True(SceneExitInterceptor.s_AllowNextLoadScene);
            Assert.Contains(logLines, l => l.Contains("reason=merge-question-answered"));
        }

        [Fact]
        public void WithAutoMergeOff_EveryExitThatAsksGoesThrough()
        {
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            Assert.False(GoesThrough(GameScenes.SPACECENTER));
            StashFinishedTree("pend");
            Assert.True(GoesThrough(GameScenes.SPACECENTER));
        }

        // The quit without saving asks nothing and waits for its repeat (NoSaveSceneExitTests).
        [Fact]
        public void AQuitWithoutSaving_StaysWithTheMod_ExceptInAReFly()
        {
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            StashFinishedTree("pend");
            NoSaveSceneExit.NoteConfirmExit(frame);
            Assert.False(GoesThrough(GameScenes.SPACECENTER));
            ArmReFly();
            Assert.True(GoesThrough(GameScenes.SPACECENTER));
        }

        [Fact]
        public void ARewatchAndAReFlyStart_GoThrough()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            Assert.True(GoesThrough(GameScenes.FLIGHT));
            RewatchSession.SetStateForTesting(RewatchState.Returning, "t1", "r1");
            Assert.True(GoesThrough(GameScenes.SPACECENTER));
            RewatchSession.ResetForTesting();
            Assert.False(GoesThrough(GameScenes.FLIGHT));
            RewindInvokeContext.Pending = true;
            Assert.True(GoesThrough(GameScenes.FLIGHT));
            Assert.False(GoesThrough(GameScenes.SPACECENTER));
        }

        // catches: the switch done in place, or its reload held, with the left ship's recording
        // already closed and the once-a-second check starting it again.
        [Fact]
        public void ASwitchToAFarShip_ReloadsTheFlightAtOnce()
        {
            bool result = true;
            Assert.True(Seamless.LetTheModSwitch(true, targetLoaded: true, targetPid: 7u, ref result));
            Assert.True(Seamless.LetTheModSwitch(false, targetLoaded: false, targetPid: 0u, ref result));
            Assert.False(GoesThrough(GameScenes.FLIGHT));

            Assert.False(Seamless.LetTheModSwitch(true, targetLoaded: false, targetPid: 7u, ref result));
            Assert.False(result);
            Assert.True(GoesThrough(GameScenes.FLIGHT));
            Assert.Contains(logLines, l => l.Contains("reason=ship-switch"));
            frame++;
            Assert.False(GoesThrough(GameScenes.FLIGHT));
        }

        // catches: a load let through while the mod repeats its own or is on its way out, which
        // would run it twice.
        [Fact]
        public void WhileTheModIsBusy_ItsOwnAnswerStands()
        {
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            Assert.True(GoesThrough(GameScenes.FLIGHT));
            SeamlessShape.Transitions.instance.phase = SeamlessShape.Transitions.Phase.Depart;
            Assert.False(GoesThrough(GameScenes.FLIGHT));
            SeamlessShape.Transitions.instance.phase = SeamlessShape.Transitions.Phase.Idle;
            SeamlessShape.Transitions.bypass = true;
            Assert.False(GoesThrough(GameScenes.FLIGHT));
            SeamlessShape.Transitions.bypass = false;
            SeamlessShape.Transitions.instance = null;
            Assert.False(GoesThrough(GameScenes.FLIGHT));
        }

        // Lines: off while the mod's camera flies, back for the picture it dissolves over the Tracking
        // Station. Marks painted over the screen would lie on top of that picture: off until it is done.
        [Theory]
        [InlineData("Idle", false, false)]
        [InlineData("Depart", true, true)]
        [InlineData("Capture", true, true)]
        [InlineData("PendingLoad", true, true)]
        [InlineData("Loading", false, true)]
        [InlineData("Arrive", true, true)]
        [InlineData("ArriveKsc", true, true)]
        [InlineData("Reveal", false, true)]
        public void WhileTheModFliesTheCamera_TheMapLinesAreOff(string phase, bool lines, bool marks)
        {
            SeamlessShape.Transitions.instance.phase = (SeamlessShape.Transitions.Phase)Enum.Parse(
                typeof(SeamlessShape.Transitions.Phase), phase);
            MapPictureHold.MapHoldAnswer state = Seamless.ReadMapHold(Mod);
            Assert.Equal(lines, state.Lines);
            Assert.Equal(marks, state.Marks);
            Assert.Equal(marks ? "Seamless" : null, state.By);
        }

        [Fact]
        public void TheMapHold_FollowsTheMod_FrameByFrame()
        {
            Assert.False(MapPictureHold.LinesHidden);
            Assert.False(MapPictureHold.MarksHidden);
            MapPictureHold.FrameForTesting = () => frame;
            int reads = 0;
            MapPictureHold.SetSource(() => { reads++; return Seamless.ReadMapHold(Mod); });
            Assert.False(MapPictureHold.LinesHidden);
            SeamlessShape.Transitions.instance.phase = SeamlessShape.Transitions.Phase.Depart;
            frame++;
            Assert.True(MapPictureHold.LinesHidden);
            Assert.True(MapPictureHold.MarksHidden);
            Assert.Equal(2, reads);
            SeamlessShape.Transitions.instance.phase = SeamlessShape.Transitions.Phase.Idle;
            frame++;
            Assert.False(MapPictureHold.LinesHidden);
            SeamlessShape.Transitions.instance = null;
            frame++;
            Assert.False(MapPictureHold.MarksHidden);
        }

        [Fact]
        public void AModWithoutThoseFields_LeavesTheLinesOn_WithAWarning()
        {
            MapPictureHold.MapHoldAnswer state = Seamless.ReadMapHold(typeof(SeamlessShape.OtherTransitions));
            Assert.False(state.Lines);
            Assert.False(state.Marks);
            Assert.Contains(logLines, l => l.Contains("[WARN][Seamless]") && l.Contains("they stay on"));
        }

        // catches: one of the places that put a replay's line, icon or mark on the map every frame no
        // longer asking first. None of them can run outside the game.
        [Theory]
        [InlineData("Display/GhostTrajectoryPolylineRenderer.cs", "private void OnMapCameraPreCull(", "MapPictureHold.LinesHidden", "TryDrawOwnedLeg(")]
        [InlineData("Patches/GhostOrbitLinePatch.cs", "private static void PostfixCore(", "MapPictureHold.LinesHidden", "line.active = lineActive;")]
        [InlineData("Controllers/GhostIconPlacementPass.cs", "private void ApplyToRenderer(", "MapPictureHold.LinesHidden", "renderer.drawMode = ")]
        [InlineData("Controllers/ParsekTrackingStation.cs", "void OnGUI()", "MapPictureHold.MarksHidden", "DrawAtmosphericMarkers();")]
        public void EveryPlaceThatDraws_AsksFirst(string file, string method, string question, string draw)
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(),
                "Source", "Parsek", file));
            int start = code.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method);
            int asked = code.IndexOf(question, start, StringComparison.Ordinal);
            int drawn = code.IndexOf(draw, start, StringComparison.Ordinal);
            Assert.True(asked > 0 && drawn > asked, question + " before " + draw);
        }

        // Harmony binds the prefixes to the mod's own methods and takes their answers.
        [Fact]
        public void ThePrefixes_FitTheModsMethods()
        {
            var harmony = new Harmony("parsek.tests.seamless");
            try
            {
                harmony.Patch(Seamless.Resolve(Mod, Seamless.AllowLoadSceneMethod),
                    prefix: new HarmonyMethod(typeof(SeamlessLoadPatch).GetMethod("Prefix", Private)));
                Assert.False(SeamlessShape.Transitions.AllowLoadScene(GameScenes.FLIGHT));
                RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
                Assert.True(SeamlessShape.Transitions.AllowLoadScene(GameScenes.FLIGHT));
            }
            finally
            {
                harmony.UnpatchAll("parsek.tests.seamless");
            }
        }

        private const BindingFlags Private = BindingFlags.Static | BindingFlags.NonPublic;

        [Fact]
        public void AnotherShape_IsNotResolved()
        {
            Assert.NotNull(Seamless.Resolve(Mod, Seamless.TakeOverSwitchMethod));
            Type other = typeof(SeamlessShape.OtherTransitions);
            Assert.Null(Seamless.Resolve(other, Seamless.AllowLoadSceneMethod));
            Assert.Null(Seamless.Resolve(other, Seamless.TakeOverSwitchMethod));
            Assert.Null(Seamless.Resolve(null, Seamless.AllowLoadSceneMethod));
        }

        [Theory]
        [InlineData(typeof(SeamlessLoadPatch))]
        [InlineData(typeof(SeamlessSwitchPatch))]
        public void WithoutTheMod_ThePatchesAreSkipped(Type patch)
        {
            Assert.Equal(false, patch.GetMethod("Prepare", Private).Invoke(null, new object[] { null }));
            Assert.DoesNotContain(logLines, l => l.Contains("[Seamless]"));
        }
    }
}
