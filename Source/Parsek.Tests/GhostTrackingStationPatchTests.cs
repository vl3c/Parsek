using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class GhostTrackingStationPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostTrackingStationPatchTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            GhostTrackingStationSelection.ClearSelectedGhostForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            GhostTrackingStationSelection.ClearSelectedGhostForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>Stock's SpaceTracking.Start empties FlightGlobals' id tables and then runs
        /// buildVesselsList: the prefix puts the ghosts created before that Start back
        /// (todo TS-GHOST-MISSING-FROM-ID-TABLE).</summary>
        [Fact]
        public void BuildVesselsListPrefix_PutsTheGhostsBackIntoTheIdTable_BeforeAnythingElse()
        {
            string src = SourceTextCache.ReadAllText(System.IO.Path.GetFullPath(
                System.IO.Path.Combine("..", "..", "..", "..", "Parsek", "Patches", "GhostTrackingStationPatch.cs")));
            int patch = src.IndexOf("class GhostTrackingBuildVesselsListPatch", StringComparison.Ordinal);
            int prefix = src.IndexOf("static void Prefix()", patch, StringComparison.Ordinal);
            int refill = src.IndexOf("GhostMapPresence.RefillVesselIdTable();", prefix, StringComparison.Ordinal);
            int renderers = src.IndexOf("GhostMapPresence.EnsureGhostOrbitRenderers();", prefix, StringComparison.Ordinal);
            Assert.True(patch >= 0 && prefix > patch);
            Assert.True(refill > prefix && refill < renderers);
        }

        // ---- Stack-trace fixtures ----
        //
        // THE FORMAT THE SHIPPED GAME PRINTS FOR THIS METHOD, copied character-for-character
        // (leading whitespace and all) from the flown log
        // 2026-08-01_1628_H23-tracking-station_shots/KSP.log:12071-12073. Harmony replaces
        // buildVesselsList with a DynamicMethod, so Mono renders its frame as a
        // `(wrapper dynamic-method)` line with NO `[0x..]` on it — while the frames UNDER it do
        // carry offsets. Both halves are load-bearing: the first is why the IL-offset gate abstains
        // against a real trace, the second is why the resolver must not read an offset off a
        // neighbouring frame just because it kept scanning.
        //
        // ONE HEDGE, since the name invites a stronger reading than the evidence carries. This is
        // the trace as KSP.log RENDERS it, i.e. after the exception finished unwinding out into
        // onVesselDestroyed and EventData.Fire. The Finalizer reads __exception.StackTrace while
        // the exception is still inside the wrapper, so the two outer frames are probably not there
        // yet at the moment the code under test runs. That makes this fixture a STRICTLY HARDER
        // input than production - a real Finalizer read has fewer offsets lying around to steal,
        // not more - so the neighbour-theft property it pins is still a real property.
        //
        // Until 2026-08-02 no cell in this file used this format, and the gate was pinned entirely
        // by the synthetic fixtures below — real against the fixture, inert against the game
        // (BUILDVESSELSLIST-IL-OFFSET-GATE-INERT). Cells default to this constant now; a cell that
        // uses a synthetic offset says why.
        private const string ProductionWrapperStackTrace =
            "  at (wrapper dynamic-method) KSP.UI.Screens.SpaceTracking.KSP.UI.Screens.SpaceTracking.buildVesselsList_Patch2(KSP.UI.Screens.SpaceTracking)\n" +
            "  at KSP.UI.Screens.SpaceTracking.onVesselDestroyed (Vessel v) [0x000f8] in <4b449f2841f84227adfaad3149c8fdba>:0 \n" +
            "  at EventData`1[T].Fire (T data) [0x000b0] in <4b449f2841f84227adfaad3149c8fdba>:0";

        // The SYNTHETIC offset-bearing fixtures, kept deliberately and kept FEW. KSP 1.12.5 +
        // Harmony do not print this shape for this method, so a cell built on one proves the gate's
        // ARITHMETIC and nothing about the game.
        //
        // THE ARITHMETIC IS A TWO-VALUE ACCEPT-LIST, NOT A TWO-WAY BRANCH, so it takes THREE
        // fixtures and not two: each accepted constant needs its own, or one of them can be changed
        // to any value - or dropped from the disjunction entirely - with every cell still green.
        // That was true of 0x00b4 until 2026-08-02 and is exactly the fixture-shaped hole this file
        // is meant to have stopped having.
        private const string OrbitRendererLoadOffsetStackTrace =
            "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0x000b4] in <filename unknown>:0";
        private const string KnownStockOffsetStackTrace =
            "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0x000b9] in <filename unknown>:0";
        private const string OtherStockOffsetStackTrace =
            "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0x00063] in <filename unknown>:0";

        // Mono pads to five hex digits; this drops the padding to pin the `marker + 3` index into
        // "[0x" on its own. With the index one too high the payload parses as 0x9 instead of 0xb9,
        // which the gate then vetoes - a change every zero-padded fixture above absorbs silently,
        // because stripping a leading zero leaves the value identical.
        private const string UnpaddedKnownStockOffsetStackTrace =
            "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0xb9] in <filename unknown>:0";

        // A DIFFERENT type's method of the same bare name. Pins that the frame filter matches the
        // QUALIFIED `SpaceTracking.buildVesselsList`: loosen it to a bare `buildVesselsList` and
        // this frame's offset gets read as though it were stock's.
        private const string ForeignTypeSameMethodNameStackTrace =
            "at Contoso.SomeOtherScreen.buildVesselsList () [0x00063] in <filename unknown>:0";

        [Fact]
        public void BuildVesselsListFinalizer_KnownGhostMissingRendererNre_Suppresses()
        {
            // The canonical #556 case, now driven by the trace the game really prints.
            //
            // IT DOUBLES AS THE NEIGHBOUR-THEFT GUARD, which is why it uses the full three-frame
            // trace rather than the wrapper line alone. The frame directly under the wrapper carries
            // [0x000f8]; if the resolver ever read an offset off a frame that does not name
            // buildVesselsList, it would resolve 0x000f8, find it is neither orbitRenderer load,
            // veto — and this cell would red with the exception returned instead of suppressed.
            var exception = new NullReferenceException("orbit renderer click handler");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ghostMissingOrbitRenderers=1")
                // The gate abstained, and the log says so. `none` is the reading every production
                // trace produces; it is reported precisely because its invisibility is what let the
                // inert gate survive from #556.
                && line.Contains("ilOffset=none"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_KnownGhostMissingRendererNreAtTheKnownStockOffset_Suppresses()
        {
            // THE RETAINED OFFSET-BEARING CASE. Pins the accept half of the gate's arithmetic: an
            // offset that IS one of the two vessel.orbitRenderer loads must not veto. Paired with
            // ..._NreAtDifferentStockOffset_... below, which pins the veto half.
            var exception = new NullReferenceException("orbit renderer click handler");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: KnownStockOffsetStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ilOffset=0x000b9"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreAtTheOrbitRendererLoadOffset_Suppresses()
        {
            // THE SECOND ACCEPTED CONSTANT, 0x00b4, which nothing pinned before 2026-08-02. Without
            // this cell, BuildVesselsListOrbitRendererLoadOffset can be changed to any value, or its
            // whole conjunct deleted from StackTraceRulesOutKnownGhostRendererNre, with all sixty
            // other cells still green - because every other offset fixture uses 0x000b9 or 0x00063.
            var exception = new NullReferenceException("orbit renderer load");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: OrbitRendererLoadOffsetStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ilOffset=0x000b4"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_OffsetWithoutMonoZeroPadding_ParsesTheWholePayload()
        {
            // Pins `int start = marker + 3` - the index just past "[0x". Every other offset fixture
            // is zero-padded to Mono's five digits, so an index one too high eats a leading zero and
            // parses to the SAME value; only an unpadded payload can tell the difference. Here
            // marker+4 yields "9" -> 0x9, which is neither orbitRenderer load, so the gate vetoes
            // and this cell reds.
            var exception = new NullReferenceException("orbit renderer click handler, unpadded");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: UnpaddedKnownStockOffsetStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ilOffset=0x000b9"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_SameMethodNameOnAnotherType_IsNotReadAsThisMethodsOffset()
        {
            // Pins the QUALIFIED name match. The trace is the production wrapper plus a frame for a
            // different type's identically-named method carrying 0x00063. Loosen the filter to a bare
            // `buildVesselsList` and the resolver reads that 0x00063, vetoes, and this cell reds.
            //
            // Complements the neighbour-theft guard on the canonical cell above: that one covers a
            // DIFFERENTLY-named frame, this one covers a SAME-named frame on a foreign type. The
            // filter has to reject both, and only one of them was pinned.
            var exception = new NullReferenceException("orbit renderer click handler");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: ProductionWrapperStackTrace + "\n" + ForeignTypeSameMethodNameStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ilOffset=none"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_OffsetBearingFrameBelowTheHarmonyWrapper_VetoesAndWarns()
        {
            // THE CELL THAT PINS THE CONTINUE-SCAN, and the only one that does.
            //
            // The wrapper frame matches `SpaceTracking.buildVesselsList` and carries no offset; a
            // LATER frame for the same method carries one. The resolver must skip the first and
            // find the second. Before the 2026-08-02 fix it returned false at the first match, so
            // the veto never fired and this context — fully #195-shaped — SUPPRESSED.
            //
            // Mutation-tested: turn the `if (marker < 0) continue;` in TryFindBuildVesselsListIlOffset
            // back into `return false` and this cell reds (result null, no warn). No other cell in
            // this file moves.
            //
            // THE INTERVENING NON-MATCHING FRAME IS LOAD-BEARING, not scene-setting. It is what
            // separates "scan EVERY matching frame" — which is what the resolver's doc block
            // promises — from "scan until the first frame that does not match": with the frame-name
            // `continue` turned into a `break`, the scan stops at onVesselDestroyed, never reaches
            // the offset below it, abstains, and this #195-shaped context SUPPRESSES. That is the
            // over-suppression direction, and until 2026-08-02 no cell caught it, because both
            // multi-frame fixtures happened to place their matching frames adjacently.
            //
            // The trace shape is synthetic by necessity — the game prints the wrapper alone, and a
            // shape it does produce cannot exercise a scan past the first frame. This pins the
            // resolver's contract, NOT a claim that the gate fires in production; it does not.
            var exception = new NullReferenceException("unrelated stock NRE below the wrapper");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace:
                    "  at (wrapper dynamic-method) KSP.UI.Screens.SpaceTracking.KSP.UI.Screens.SpaceTracking.buildVesselsList_Patch2(KSP.UI.Screens.SpaceTracking)\n"
                    + "  at KSP.UI.Screens.SpaceTracking.onVesselDestroyed (Vessel v) [0x000f8] in <4b449f2841f84227adfaad3149c8fdba>:0 \n"
                    + OtherStockOffsetStackTrace);

            Assert.Same(exception, result);
            Assert.DoesNotContain(logLines, line => line.Contains("Suppressed"));
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ilOffset=0x00063"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_UnusableOffsetFramesDoNotEndTheScan_VetoesOnTheNextFrame()
        {
            // Same contract as the cell above for the other two ways a matching frame can yield no
            // offset: a truncated "[0x" with no closing bracket, and hex that does not parse. Each
            // is one frame with nothing on it, not a verdict about the trace.
            var exception = new NullReferenceException("unrelated stock NRE after malformed frames");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace:
                    "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0x truncated\n"
                    + "at KSP.UI.Screens.SpaceTracking.buildVesselsList () [0xZZZZZ] in <filename unknown>:0\n"
                    + OtherStockOffsetStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ilOffset=0x00063"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NoStackTraceAtAll_DoesNotVeto()
        {
            // A null trace is the same abstention as an offsetless one: no evidence either way, so
            // the live scan's counts decide alone. Harmony hands the Finalizer __exception.StackTrace,
            // which is null for an exception that has not been thrown through a frame yet.
            var exception = new NullReferenceException("orbit renderer click handler, no trace");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: null);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ilOffset=none"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_UnrelatedException_ReturnsOriginalAndWarns()
        {
            var exception = new InvalidOperationException("stock list build failed");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("InvalidOperationException")
                && line.Contains("stock list build failed"));
            Assert.DoesNotContain(logLines, line => line.Contains("Suppressed known ghost ProtoVessel"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreWithoutGhostMissingRenderer_ReturnsOriginalAndWarns()
        {
            var exception = new NullReferenceException("stock NRE");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 3,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 0,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: false,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ghostMissingOrbitRenderers=0"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreWithEarlierNonGhostMissingRenderer_ReturnsOriginalAndWarns()
        {
            var exception = new NullReferenceException("ambiguous missing renderer");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 5,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 1,
                firstMissingOrbitRendererIsGhost: false,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("nonGhostMissingOrbitRenderers=1"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreWithLaterNonGhostMissingRenderer_Suppresses()
        {
            var exception = new NullReferenceException("ghost missing renderer first");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 5,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 1,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Null(result);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Suppressed known ghost ProtoVessel")
                && line.Contains("ghostMissingOrbitRenderers=1"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreAtDifferentStockOffset_ReturnsOriginalAndWarns()
        {
            // THE RETAINED OFFSET-BEARING VETO CASE. Delete the
            // StackTraceRulesOutKnownGhostRendererNre call from the classifier and this cell reds —
            // measured, along with the two continue-scan cells, so that mutation reds THREE cells
            // and this is the simplest of them (the context is otherwise fully #195-shaped, so
            // without the veto it suppresses). The fixture is synthetic — see
            // KnownStockOffsetStackTrace — because a trace the game produces carries no offset to
            // disagree with.
            var exception = new NullReferenceException("unrelated stock NRE");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                exceptionStackTrace: OtherStockOffsetStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("unrelated stock NRE")
                && line.Contains("firstMissingOrbitRenderer=ghost")
                && line.Contains("ilOffset=0x00063"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NreWithPriorStockNullCandidate_ReturnsOriginalAndWarns()
        {
            var exception = new NullReferenceException("earlier stock null");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                potentialEarlierStockNullCandidateCount: 1,
                exceptionStackTrace: ProductionWrapperStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("priorStockNullCandidates=1"));
        }

        // ---- Teardown shape: the context scan itself threw (H23-tracking-station) ----
        //
        // Every case below passes scanError, so the #556 count-based class cannot fire: the
        // counts are zero because the scan never ran.
        //
        // WHAT CHANGED 2026-08-01. A `GhostTeardownScanBlind` class used to SUPPRESS the first
        // case below, attributing it from an in-progress Parsek ghost teardown. Flying it
        // (`2026-08-01_1628_H23-tracking-station`) showed the NRE this lane actually produces is
        // a stock APPLICATION-SHUTDOWN race — it fires 715 ms after Application.Quit from
        // Vessel:OnDestroy() -> onVesselDestroy -> buildVesselsList — and that
        // ParsekTrackingStation.OnDestroy -> RemoveAllGhostVessels puts OUR Die() inside that
        // same stock teardown window. The class could therefore have swallowed exactly the stock
        // bug that must stay visible, to close a hole no flight has ever shown. It was withdrawn.
        //
        // These cells pin the STANDING guarantee: a scan that failed is NEVER enough to suppress,
        // however suggestive the surrounding state — AND the two diagnostic fields ride every one
        // of those warn lines, which is what made that flight a one-flight diagnosis.
        //
        // CAUTION for anyone adding cells here. `FinalizeTeardownShape` zeroes every count, so on
        // its fixtures the #556 count check ALSO declines and the ScanError gate is not what
        // decides the outcome. The cell that actually pins that gate is
        // ...ScanThrewAfterSeeingAGhostMissingRenderer... below, and it deliberately does NOT use
        // this helper. Mutation-tested: without that cell, deleting the ScanError early-out from
        // the classifier leaves every cell in this file green.

        private const string TeardownScanError =
            "NullReferenceException: Object reference not set to an instance of an object";

        // Zeroed counts, populated scanError, no usable stack. NOTE the defaults describe the
        // shape the WITHDRAWN class would have suppressed (teardown running, ghosts registered),
        // not the shape the 2026-08-01 flight actually logged — that one read
        // ghostTeardownInProgress=0 registeredGhostMapVessels=0 and is covered by
        // ...ScanFailedOutsideGhostTeardown... below.
        private static Exception FinalizeTeardownShape(
            Exception exception,
            string scanError = TeardownScanError,
            int registeredGhostMapVessels = 2,
            bool ghostTeardownInProgress = true,
            string exceptionStackTrace = null)
        {
            return GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 0,
                ghostVesselCount: 0,
                ghostMissingOrbitRendererCount: 0,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: false,
                potentialEarlierStockNullCandidateCount: 0,
                scanError: scanError,
                exceptionStackTrace: exceptionStackTrace,
                registeredGhostMapVessels: registeredGhostMapVessels,
                ghostTeardownInProgress: ghostTeardownInProgress);
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanThrewAfterSeeingAGhostMissingRenderer_ReturnsOriginal()
        {
            // THE CELL THAT PINS THE ScanError GATE, and the only one that does.
            //
            // The scan mutates its context struct IN PLACE and its catch only appends ScanError,
            // so counts accumulated before the throw SURVIVE. This is that state: a fully
            // #195-shaped context (a ghost's missing renderer seen first, no earlier stock
            // candidate) that ALSO carries a ScanError because the walk died partway through.
            // Every other conjunct of the #556 class is satisfied, so the ScanError gate is the
            // only thing preventing a suppression here.
            //
            // Why it must not suppress: those counts mean "the first missing renderer belongs to
            // a ghost" only if the walk COMPLETED. A walk that died cannot rule out an earlier
            // non-ghost candidate it never reached. Partial evidence, not proof.
            //
            // Deliberately NOT built from FinalizeTeardownShape, which hardcodes zeroed counts -
            // on those fixtures the count check declines too and this gate is never exercised.
            var exception = new NullReferenceException("stock NRE, scan died mid-walk");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 4,
                ghostVesselCount: 1,
                ghostMissingOrbitRendererCount: 1,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: true,
                potentialEarlierStockNullCandidateCount: 0,
                scanError: TeardownScanError,
                exceptionStackTrace: ProductionWrapperStackTrace,
                registeredGhostMapVessels: 1,
                ghostTeardownInProgress: true);

            Assert.Same(exception, result);
            Assert.DoesNotContain(logLines, line => line.Contains("Suppressed"));
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ghostMissingOrbitRenderers=1")
                && line.Contains("scanError="));
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanFailedDuringGhostTeardown_StillReturnsOriginal()
        {
            // THE REGRESSION GUARD for the withdrawn class. This is its exact fixture — a
            // teardown in progress, ghosts registered, the scan dead of the same NRE — and it
            // must NOT suppress. Reachable in production: leaving the TS with a ghost still
            // registered runs RemoveAllGhostVessels (and so Die(), and so onVesselDestroy)
            // inside stock's own UI teardown, which is where the stock shutdown NRE lives.
            var exception = new NullReferenceException("stock list rebuild inside onVesselDestroy");

            Exception result = FinalizeTeardownShape(exception);

            Assert.Same(exception, result);
            Assert.DoesNotContain(logLines, line => line.Contains("Suppressed"));
            // The diagnostics are the half that was KEPT, so the warn must carry both fields:
            // this is the line that identified the real cause from a single flight.
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ghostTeardownInProgress=1")
                && line.Contains("registeredGhostMapVessels=2")
                && line.Contains("scanError="));
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanFailedOutsideGhostTeardown_ReturnsOriginalAndWarns()
        {
            // The shape actually observed in flight: no teardown running, no ghosts registered,
            // the scan dead of the same NRE as the exception. Stock's shutdown race.
            var exception = new NullReferenceException("stock NRE, no Parsek teardown running");

            Exception result = FinalizeTeardownShape(exception, ghostTeardownInProgress: false);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("ghostTeardownInProgress=0")
                && line.Contains("scanError="));
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanFailedWithNoRegisteredGhosts_ReturnsOriginalAndWarns()
        {
            // NEARLY not an independent case in production: all four teardown sites remove the pid
            // only AFTER EndGhostTeardown, so a teardown in progress almost always implies a
            // registered ghost. Not quite always - RemoveOverlapInstance raises the scope for a
            // vessel whose persistentId may be 0, and its ghostMapVesselPids removal sits behind
            // an `if (ghostPid != 0)` guard - but close enough that the pair was far weaker
            // evidence than the withdrawn class's five-conjunct framing suggested. Kept as a pin
            // that the count is REPORTED whatever it reads.
            var exception = new NullReferenceException("stock NRE with no ghosts to blame");

            Exception result = FinalizeTeardownShape(exception, registeredGhostMapVessels: 0);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("registeredGhostMapVessels=0"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanFailedSomeOtherWay_ReturnsOriginalAndWarns()
        {
            // A scan that died of something else is a DIFFERENT fault. NOTE this cell no longer
            // DISCRIMINATES on that: since the withdrawal, ANY non-empty ScanError declines, so
            // the scan's own exception type stops mattering to the outcome. Kept because the
            // type must still be REPORTED verbatim on the warn line, which is what it asserts.
            var exception = new NullReferenceException("stock NRE");

            Exception result = FinalizeTeardownShape(
                exception,
                scanError: "InvalidOperationException: Collection was modified");

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("InvalidOperationException: Collection was modified"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_ScanFailedDuringTeardownAtDifferentOffset_ReturnsOriginalAndWarns()
        {
            // WHAT THIS CELL IS AND IS NOT, because its fixture satisfies THREE separate declining
            // gates at once and it is easy to credit it with pinning one of them.
            //
            // The classifier's real order is: NRE check, then the IL-offset veto
            // (GhostTrackingStationPatch.ClassifyBuildVesselsListException), then the ScanError
            // early-out, then the counts. On THIS fixture the offset gate declines FIRST — 0x00063
            // is neither orbitRenderer load — and if it did not, the non-empty scanError would, and
            // if THAT did not, FinalizeTeardownShape's zeroed counts would. Triply inert.
            //
            // (1) It pins NO INDIVIDUAL GATE. Delete any one of the three and it stays green.
            // (2) It pins NO ORDERING either, and nothing in this file does or can: every gate
            //     returns the same Unclassified and none of them logs a distinguishing token, so
            //     swapping the offset gate and the ScanError gate leaves the whole suite green.
            //     (An earlier version of this comment asserted the reverse order as though the cell
            //     depended on it. It does not, and the order it named was wrong.)
            // (3) What it DOES pin is the end-to-end guarantee, which is worth a cell on its own:
            //     an NRE during teardown, at an unrelated offset, with a dead scan, comes back
            //     VISIBLE and warns — by whichever gate reaches it first.
            //
            // The gates that ARE isolated: the veto half of the offset check by
            // ..._NreAtDifferentStockOffset_..., ..._OffsetBearingFrameBelowTheHarmonyWrapper_...
            // and ..._UnusableOffsetFramesDoNotEndTheScan_...; its accept half by
            // ..._KnownGhostMissingRendererNreAtTheKnownStockOffset_... and
            // ..._NreAtTheOrbitRendererLoadOffset_...; the ScanError gate by
            // ..._ScanThrewAfterSeeingAGhostMissingRenderer_.... All of those pass an EMPTY
            // scanError or non-zero counts, and so actually reach the gate they name.
            var exception = new NullReferenceException("unrelated stock NRE during teardown");

            Exception result = FinalizeTeardownShape(
                exception,
                exceptionStackTrace: OtherStockOffsetStackTrace);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("unrelated stock NRE during teardown"));
        }

        [Fact]
        public void BuildVesselsListFinalizer_NonNreDuringGhostTeardown_ReturnsOriginalAndWarns()
        {
            var exception = new InvalidOperationException("stock list build failed during teardown");

            Exception result = FinalizeTeardownShape(exception);

            Assert.Same(exception, result);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("exception left visible")
                && line.Contains("InvalidOperationException"));
        }

        [Fact]
        public void GhostTeardownScope_Nests_AndFloorsAtZero()
        {
            Assert.False(GhostMapPresence.IsGhostTeardownInProgress);

            GhostMapPresence.BeginGhostTeardown();
            GhostMapPresence.BeginGhostTeardown();
            Assert.True(GhostMapPresence.IsGhostTeardownInProgress);

            GhostMapPresence.EndGhostTeardown();
            // RemoveAllGhostVessels wraps a loop that the per-ghost removers can also enter, so
            // the flag must stay raised until the OUTERMOST scope leaves.
            Assert.True(GhostMapPresence.IsGhostTeardownInProgress);

            GhostMapPresence.EndGhostTeardown();
            Assert.False(GhostMapPresence.IsGhostTeardownInProgress);

            // An unbalanced decrement must not latch the flag inverted for the session.
            GhostMapPresence.EndGhostTeardown();
            Assert.False(GhostMapPresence.IsGhostTeardownInProgress);
            GhostMapPresence.BeginGhostTeardown();
            Assert.True(GhostMapPresence.IsGhostTeardownInProgress);
            GhostMapPresence.EndGhostTeardown();
            Assert.False(GhostMapPresence.IsGhostTeardownInProgress);
        }

        /// <summary>
        /// P3-05: the Tracking Station selection refuses a ghost a foreign lane owns before the
        /// own recording lookup, with one Verbose GhostMap line naming its site.
        /// </summary>
        [Fact]
        public void SelectGhost_ForeignLaneGhost_IsRefusedWithOneLine()
        {
            GhostMapVessels.RegisterForeignForTesting(8080u, "lane-F", "rec-F4");

            Assert.True(GhostTrackingStationSelection.ShouldRefuseForeignLaneGhost(8080u));

            Assert.Single(logLines, l => l.Contains("foreign-lane ghost"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][GhostMap]")
                && l.Contains("foreign-lane ghost ts-select pid=8080 lane=lane-F recording=rec-F4"));
            Assert.False(GhostTrackingStationSelection.HasSelectedGhost);
        }

        [Fact]
        public void SelectGhost_OwnTimelineGhostAndNonGhost_AreNotRefused()
        {
            GhostMapVessels.Register(8081u, GhostMapVesselOwner.OwnTimeline);
            GhostMapVessels.RegisterForeignForTesting(8080u, "lane-F", "rec-F4");

            Assert.False(GhostTrackingStationSelection.ShouldRefuseForeignLaneGhost(8081u));
            Assert.False(GhostTrackingStationSelection.ShouldRefuseForeignLaneGhost(9999u));
            Assert.DoesNotContain(logLines, l => l.Contains("foreign-lane ghost"));
        }

        [Fact]
        public void TryClearSelectedVessel_WithPrivateSelection_ClearsAndReturnsPrevious()
        {
            var selected = new object();
            var tracking = new FakeTrackingStation(selected);

            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousSelection,
                out string error);

            Assert.True(cleared);
            Assert.Same(selected, previousSelection);
            Assert.Null(tracking.SelectedForTesting);
            Assert.Null(error);
        }

        [Fact]
        public void TryClearSelectedVessel_WithSetVesselMethod_DoesNotCallSetVessel()
        {
            var selected = new object();
            var tracking = new FakeTrackingStationWithSetVessel(selected);

            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousSelection,
                out string error);

            Assert.True(cleared);
            Assert.Same(selected, previousSelection);
            Assert.Null(tracking.SelectedForTesting);
            Assert.False(tracking.SetVesselCalled);
            Assert.Null(error);
        }

        [Fact]
        public void TryClearSelectedVessel_WithNoSelection_ReturnsFalseWithoutError()
        {
            var tracking = new FakeTrackingStation(null);

            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousSelection,
                out string error);

            Assert.False(cleared);
            Assert.Null(previousSelection);
            Assert.Null(tracking.SelectedForTesting);
            Assert.Null(error);
        }

        [Fact]
        public void TryClearSelectedVessel_WithoutPrivateField_ReportsReflectionError()
        {
            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(
                new object(),
                out object previousSelection,
                out string error);

            Assert.False(cleared);
            Assert.Null(previousSelection);
            Assert.Equal("selectedVessel field not found", error);
        }

        [Fact]
        public void TryGetSelectedVesselPid_WithPrivateSelection_ReturnsPid()
        {
            var tracking = new FakeTrackingStation(new FakeSelectedVessel(456u));

            bool ok = GhostTrackingStationSelection.TryGetSelectedVesselPid(
                tracking,
                out uint selectedPid,
                out string error);

            Assert.True(ok);
            Assert.Equal(456u, selectedPid);
            Assert.Null(error);
        }

        [Fact]
        public void TryGetSelectedVesselPid_WithNoSelection_ReturnsZeroWithoutError()
        {
            var tracking = new FakeTrackingStation(null);

            bool ok = GhostTrackingStationSelection.TryGetSelectedVesselPid(
                tracking,
                out uint selectedPid,
                out string error);

            Assert.True(ok);
            Assert.Equal(0u, selectedPid);
            Assert.Null(error);
        }

        [Fact]
        public void TrySelectTrackingStationVessel_WithSetVesselMethod_SelectsSpawnedVessel()
        {
            var spawned = new object();
            var tracking = new FakeTrackingStation(null);

            bool selected = GhostMapPresence.TrySelectTrackingStationVessel(
                tracking,
                spawned,
                out string error);

            Assert.True(selected);
            Assert.Same(spawned, tracking.SelectedForTesting);
            Assert.Equal(1, tracking.SetVesselCalls);
            Assert.Null(error);
        }

        [Fact]
        public void TrySelectTrackingStationVessel_WithTwoArgumentSetVessel_UsesStockSignatureAndDoesNotKeepFocus()
        {
            var spawned = new object();
            var tracking = new FakeTrackingStationWithTwoArgumentSetVessel();

            bool selected = GhostMapPresence.TrySelectTrackingStationVessel(
                tracking,
                spawned,
                out string error);

            Assert.True(selected);
            Assert.Same(spawned, tracking.SelectedForTesting);
            Assert.Equal(1, tracking.TwoArgumentSetVesselCalls);
            Assert.False(tracking.LastKeepFocus);
            Assert.Null(error);
        }

        [Fact]
        public void TrySelectTrackingStationVessel_WithBothSetVesselOverloads_PrefersTwoArgumentStockSignature()
        {
            var spawned = new object();
            var tracking = new FakeTrackingStationWithBothSetVesselOverloads();

            bool selected = GhostMapPresence.TrySelectTrackingStationVessel(
                tracking,
                spawned,
                out string error);

            Assert.True(selected);
            Assert.Same(spawned, tracking.SelectedForTesting);
            Assert.Equal(1, tracking.TwoArgumentSetVesselCalls);
            Assert.Equal(0, tracking.OneArgumentSetVesselCalls);
            Assert.False(tracking.LastKeepFocus);
            Assert.Null(error);
        }

        [Fact]
        public void BuildTrackingStationSetVesselArguments_TwoArgumentMethod_AppendsKeepFocus()
        {
            var method = typeof(FakeTrackingStationWithTwoArgumentSetVessel)
                .GetMethod("SetVessel");
            var spawned = new object();

            object[] args = GhostMapPresence.BuildTrackingStationSetVesselArguments(
                method,
                spawned,
                keepFocus: true);

            Assert.Equal(2, args.Length);
            Assert.Same(spawned, args[0]);
            Assert.Equal(true, args[1]);
        }

        // KSP 1.12.5 only exposes SetVessel(Vessel, bool); the TS Fly canary probes
        // through this resolver instead of GetMethod with a one-arg signature.
        [Fact]
        public void FindTrackingStationSetVesselMethod_TwoArgumentOnlyType_ResolvesStockSignature()
        {
            var method = GhostMapPresence.FindTrackingStationSetVesselMethod(
                typeof(FakeTrackingStationWithTwoArgumentSetVessel),
                typeof(object));

            Assert.NotNull(method);
            Assert.Equal(2, method.GetParameters().Length);
        }

        [Fact]
        public void FindTrackingStationSetVesselMethod_NoSetVessel_ReturnsNull()
        {
            Assert.Null(GhostMapPresence.FindTrackingStationSetVesselMethod(
                typeof(object),
                typeof(object)));
        }

        [Fact]
        public void TryInvokeTrackingStationVesselListRefresh_WithBuildMethod_RebuildsListAndLogs()
        {
            var tracking = new FakeTrackingStation(null);

            bool refreshed = GhostMapPresence.TryInvokeTrackingStationVesselListRefresh(
                tracking,
                "test-refresh",
                out string error);

            Assert.True(refreshed);
            Assert.Equal(1, tracking.BuildVesselsListCalls);
            Assert.Null(error);
            Assert.Contains(logLines, line =>
                line.Contains("[INFO][GhostMap]")
                && line.Contains("Tracking Station vessel list refreshed")
                && line.Contains("reason=test-refresh"));
        }

        [Fact]
        public void TryInvokeTrackingStationVesselListRefresh_WithoutBuildMethod_ReturnsError()
        {
            bool refreshed = GhostMapPresence.TryInvokeTrackingStationVesselListRefresh(
                new object(),
                "missing-method",
                out string error);

            Assert.False(refreshed);
            Assert.Equal("buildVesselsList method not found", error);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("Tracking Station vessel list refresh failed")
                && line.Contains("missing-method")
                && line.Contains("buildVesselsList method not found"));
        }

        [Fact]
        public void TryInvokeTrackingStationVesselListRefresh_WhenBuildThrows_ReturnsError()
        {
            bool refreshed = GhostMapPresence.TryInvokeTrackingStationVesselListRefresh(
                new FakeTrackingStationWithThrowingBuildList(),
                "throwing-build",
                out string error);

            Assert.False(refreshed);
            Assert.Equal("buildVesselsList threw InvalidOperationException: stock rebuild failed", error);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("Tracking Station vessel list refresh failed")
                && line.Contains("throwing-build")
                && line.Contains("stock rebuild failed"));
        }

        [Theory]
        [InlineData(0, 0, 0, 0, false)]
        [InlineData(0, 0, 1, 0, true)]
        [InlineData(0, 0, 0, 1, true)]
        [InlineData(2, 3, 2, 3, false)]
        [InlineData(2, 3, 5, 3, true)]
        [InlineData(2, 3, 2, 4, true)]
        public void ShouldRefreshTrackingStationVesselListAfterLifecycleMutation_OnlyRefreshesOnCreateOrDestroy(
            int createdBefore,
            int destroyedBefore,
            int createdAfter,
            int destroyedAfter,
            bool expected)
        {
            Assert.Equal(expected,
                GhostMapPresence.ShouldRefreshTrackingStationVesselListAfterLifecycleMutation(
                    createdBefore,
                    destroyedBefore,
                    createdAfter,
                    destroyedAfter));
        }

        [Fact]
        public void TryClearSelectedVessel_WhenAlternatingStockSelections_ClearsEachPreviousStockTarget()
        {
            var asteroid = new object();
            var comet = new object();
            var tracking = new FakeTrackingStation(asteroid);

            bool clearedAsteroid = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousAsteroid,
                out string asteroidError);

            tracking.SetSelectedForTesting(comet);

            bool clearedComet = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousComet,
                out string cometError);

            Assert.True(clearedAsteroid);
            Assert.Same(asteroid, previousAsteroid);
            Assert.Null(asteroidError);
            Assert.True(clearedComet);
            Assert.Same(comet, previousComet);
            Assert.Null(cometError);
            Assert.Null(tracking.SelectedForTesting);
        }

        [Fact]
        public void ClearSelectedGhost_WhenStockSelectionArrives_RemovesParsekGhostSelection()
        {
            GhostTrackingStationSelection.SetSelectedGhostForTesting(
                new TrackingStationGhostSelectionInfo(
                    553u,
                    "Ghost: Probe",
                    3,
                    "rec-553",
                    100.0,
                    200.0,
                    TerminalState.Orbiting,
                    false,
                    0u,
                    hasRecording: true));

            GhostTrackingStationSelection.ClearSelectedGhost("stock asteroid selected");

            Assert.False(GhostTrackingStationSelection.HasSelectedGhost);
        }

        [Fact]
        public void BuildActionStates_WithEligibleRecording_EnablesOnlyMaterializeAndOmitsNonTsActions()
        {
            var context = new TrackingStationGhostActionContext(
                hasGhostVessel: true,
                canFocus: true,
                canSetTarget: true,
                recordingIndex: 2,
                hasRecording: true,
                materializeEligible: true,
                materializeReason: null,
                alreadyMaterialized: false);

            TrackingStationGhostActionState[] states =
                TrackingStationGhostActionPresentation.BuildActionStates(context);

            TrackingStationGhostActionState materialize = FindState(states, TrackingStationGhostActionKind.Materialize);

            Assert.True(materialize.Enabled);
            Assert.Equal(TrackingStationGhostActionSafety.SafeWhenEligible, materialize.Safety);

            // Native Tracking Station selection already focuses the ghost, and
            // permanently-disabled stock actions are no longer rendered, so
            // BuildActionStates must not return them at all — callers iterate
            // the array, so leftover entries would re-introduce the dead
            // button row.
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.Focus);
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.Fly);
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.Delete);
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.Recover);
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.SetTarget);
            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.ShowRecording);
            Assert.Single(states);
        }

        [Fact]
        public void DisableStockActionButtons_NullTracking_ReturnsFalseFlags()
        {
            GhostTrackingStationSelection.DisableStockActionButtons(
                null,
                out bool flyDisabled,
                out bool deleteDisabled,
                out bool recoverDisabled);

            Assert.False(flyDisabled);
            Assert.False(deleteDisabled);
            Assert.False(recoverDisabled);
        }

        [Fact]
        public void BuildActionStates_BeforeRecordingEnd_EnablesMaterializeViaFastForward()
        {
            var context = new TrackingStationGhostActionContext(
                hasGhostVessel: true,
                canFocus: true,
                canSetTarget: true,
                recordingIndex: 1,
                hasRecording: true,
                materializeEligible: false,
                materializeReason: GhostMapPresence.TrackingStationSpawnSkipBeforeEnd,
                alreadyMaterialized: false,
                materializeFastForwardEligible: true);

            TrackingStationGhostActionState[] states =
                TrackingStationGhostActionPresentation.BuildActionStates(context);

            TrackingStationGhostActionState materialize = FindState(states, TrackingStationGhostActionKind.Materialize);

            Assert.True(materialize.Enabled);
            Assert.Contains("Warp to the endpoint", materialize.Reason);
        }

        [Fact]
        public void BuildActionStates_BeforeRecordingEndWithoutEndpointEligibility_DisablesMaterialize()
        {
            var context = new TrackingStationGhostActionContext(
                hasGhostVessel: true,
                canFocus: true,
                canSetTarget: true,
                recordingIndex: 1,
                hasRecording: true,
                materializeEligible: false,
                materializeReason: GhostMapPresence.TrackingStationSpawnSkipBeforeEnd,
                alreadyMaterialized: false);

            TrackingStationGhostActionState[] states =
                TrackingStationGhostActionPresentation.BuildActionStates(context);

            TrackingStationGhostActionState materialize = FindState(states, TrackingStationGhostActionKind.Materialize);

            Assert.False(materialize.Enabled);
            Assert.Contains("endpoint is not eligible", materialize.Reason);
        }

        [Fact]
        public void BuildActionStates_ChainGhostWithoutRecording_DisablesMaterialize()
        {
            var context = new TrackingStationGhostActionContext(
                hasGhostVessel: true,
                canFocus: true,
                canSetTarget: true,
                recordingIndex: -1,
                hasRecording: false,
                materializeEligible: false,
                materializeReason: "no-recording",
                alreadyMaterialized: false);

            TrackingStationGhostActionState[] states =
                TrackingStationGhostActionPresentation.BuildActionStates(context);

            TrackingStationGhostActionState materialize = FindState(states, TrackingStationGhostActionKind.Materialize);

            Assert.DoesNotContain(states, s => s.Kind == TrackingStationGhostActionKind.ShowRecording);
            Assert.False(materialize.Enabled);
            Assert.Contains("No committed recording", materialize.Reason);
        }

        [Fact]
        public void SelectRecordingMarker_StoresSelectionWithoutGhostPid()
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-marker", pid: 123);

            GhostTrackingStationSelection.SelectRecordingMarker(4, rec, "test marker");

            Assert.True(GhostTrackingStationSelection.HasSelectedGhost);
            TrackingStationGhostSelectionInfo selection = GhostTrackingStationSelection.SelectedGhost;
            Assert.Equal(0u, selection.GhostPid);
            Assert.Equal(4, selection.RecordingIndex);
            Assert.Equal("rec-marker", selection.RecordingId);
            Assert.True(selection.HasRecording);
            Assert.True(selection.ShowPopup);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Selected Tracking Station ghost marker")
                && line.Contains("rec-marker")
                && line.Contains("showPopup=True"));
        }

        [Fact]
        public void ShouldShowPopupForSetVessel_UsesMatchingIconClickIntentWithinWindow()
        {
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                ghostPid: 365u,
                source: "vessel icon click",
                currentFrame: 100);

            Assert.True(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 365u,
                currentFrame: 110,
                out string source));
            Assert.Equal("vessel icon click", source);

            Assert.True(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 365u,
                currentFrame: 130,
                out source));
            Assert.Equal("vessel icon click", source);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Remembered Tracking Station ghost popup intent")
                && line.Contains("pid=365"));
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Applied Tracking Station ghost popup intent to SetVessel")
                && line.Contains("pid=365"));
        }

        [Fact]
        public void ShouldShowPopupForSetVessel_ExpiredOrDifferentGhost_ReturnsFalseAndClears()
        {
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                ghostPid: 365u,
                source: "vessel icon click",
                currentFrame: 100);

            Assert.False(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 365u,
                currentFrame: 131,
                out string source));
            Assert.Null(source);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Cleared Tracking Station ghost popup intent")
                && line.Contains("expired currentFrame=131 untilFrame=130"));

            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                ghostPid: 365u,
                source: "vessel icon click",
                currentFrame: 200);

            Assert.False(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 999u,
                currentFrame: 201,
                out source));
            Assert.Null(source);
            Assert.False(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 365u,
                currentFrame: 202,
                out source));
            Assert.Null(source);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Cleared Tracking Station ghost popup intent")
                && line.Contains("different-ghost requestedPid=999"));
        }

        [Fact]
        public void ClearSelectedGhost_ClearsPendingPopupIntent()
        {
            GhostTrackingStationSelection.SetSelectedGhostForTesting(
                new TrackingStationGhostSelectionInfo(
                    365u,
                    "Ghost: Test",
                    0,
                    "rec-test",
                    0,
                    10,
                    TerminalState.Landed,
                    false,
                    0u,
                    hasRecording: true));
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                ghostPid: 365u,
                source: "vessel icon click",
                currentFrame: 10);

            GhostTrackingStationSelection.ClearSelectedGhost("unit test clear");

            Assert.False(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                ghostPid: 365u,
                currentFrame: 11,
                out string source));
            Assert.Null(source);
            Assert.Contains(logLines, line =>
                line.Contains("[GhostMap]")
                && line.Contains("Cleared Tracking Station ghost popup intent")
                && line.Contains("ghost-selection-cleared unit test clear"));
        }

        [Fact]
        public void TryFocusGhostMapObject_NullVessel_ReturnsFalseAndLogs()
        {
            bool focused = GhostTrackingStationSelection.TryFocusGhostMapObject(
                vessel: null,
                source: "unit test",
                error: out string error);

            Assert.False(focused);
            Assert.Equal("vessel-null", error);
            Assert.Contains(logLines, line =>
                line.Contains("[WARN][GhostMap]")
                && line.Contains("Failed to focus Tracking Station ghost via unit test")
                && line.Contains("vessel-null"));
        }

        [Fact]
        public void BuildActionContext_WithChainSuppressedRecording_DisablesMaterialize()
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-claimed", pid: 555);
            RecordingStore.AddCommittedInternal(rec);
            var chains = new Dictionary<uint, GhostChain>
            {
                [555] = new GhostChain
                {
                    OriginalVesselPid = 555,
                    SpawnUT = rec.EndUT + 10,
                    TipRecordingId = "other-tip",
                    IsTerminated = false
                }
            };

            var selection = new TrackingStationGhostSelectionInfo(
                9001u,
                "Ghost: Claimed",
                0,
                rec.RecordingId,
                rec.StartUT,
                rec.EndUT,
                rec.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: rec.EndUT + 1,
                    chains: chains);

            Assert.False(context.MaterializeEligible);
            Assert.Equal(
                GhostMapPresence.TrackingStationSpawnSkipIntermediateGhostChainLink,
                context.MaterializeReason);
        }

        [Fact]
        public void BuildActionContext_BeforeRecordingEnd_EnablesMaterializeFastForwardWhenEndpointEligible()
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-before-end", pid: 556);
            RecordingStore.AddCommittedInternal(rec);
            var selection = new TrackingStationGhostSelectionInfo(
                9003u,
                "Ghost: Before End",
                0,
                rec.RecordingId,
                rec.StartUT,
                rec.EndUT,
                rec.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: rec.EndUT - 10,
                    chains: new Dictionary<uint, GhostChain>());
            TrackingStationGhostActionState materialize = FindState(
                TrackingStationGhostActionPresentation.BuildActionStates(context),
                TrackingStationGhostActionKind.Materialize);

            Assert.False(context.MaterializeEligible);
            Assert.True(context.MaterializeFastForwardEligible);
            Assert.Equal(
                GhostMapPresence.TrackingStationSpawnSkipBeforeEnd,
                context.MaterializeReason);
            Assert.True(materialize.Enabled);
            Assert.Contains("Warp to the endpoint", materialize.Reason);
        }

        [Theory]
        [InlineData(-10.0)] // a loop shorter than its recording: the endpoint is still ahead
        [InlineData(1000.0)] // the first run is over and its ship is not in the game
        public void BuildActionContext_LoopedReplay_DisablesMaterialize(double fromEndSeconds)
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-loop-replay", pid: 557);
            RecordingStore.AddCommittedInternal(rec);
            var selection = new TrackingStationGhostSelectionInfo(
                9004u, "Ghost: Loop", 0, rec.RecordingId, rec.StartUT, rec.EndUT,
                rec.TerminalStateValue, false, 0u, hasRecording: true);

            TrackingStationGhostActionState Materialize(bool loopReplay) => FindState(
                TrackingStationGhostActionPresentation.BuildActionStates(
                    GhostTrackingStationSelection.BuildActionContext(
                        selection,
                        hasGhostVessel: true,
                        canFocus: false,
                        canSetTarget: false,
                        currentUT: rec.EndUT + fromEndSeconds,
                        chains: new Dictionary<uint, GhostChain>(),
                        loopReplay: loopReplay)),
                TrackingStationGhostActionKind.Materialize);

            Assert.True(Materialize(false).Enabled);
            Assert.False(Materialize(true).Enabled);
            Assert.Equal("A looped replay never becomes a real vessel.", Materialize(true).Reason);
        }

        [Fact]
        public void BuildActionContext_SupersededRelation_DisablesMaterialize()
        {
            var oldRec = MakeEligibleTrackingStationRecording(id: "rec-action-old", pid: 606);
            var newRec = MakeEligibleTrackingStationRecording(id: "rec-action-new", pid: 707);
            RecordingStore.AddCommittedInternal(oldRec);
            RecordingStore.AddCommittedInternal(newRec);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_action_context",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId
                    }
                }
            });
            var selection = new TrackingStationGhostSelectionInfo(
                9002u,
                "Ghost: Superseded",
                0,
                oldRec.RecordingId,
                oldRec.StartUT,
                oldRec.EndUT,
                oldRec.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: oldRec.EndUT + 1,
                    chains: new Dictionary<uint, GhostChain>());

            Assert.Equal(0, context.RecordingIndex);
            Assert.True(context.HasRecording);
            Assert.False(context.MaterializeEligible);
            Assert.Equal(
                GhostMapPresence.TrackingStationSpawnSkipSupersededByRelation,
                context.MaterializeReason);
        }

        [Fact]
        public void BuildActionContext_BeforeRecordingEndSupersededRelation_DisablesMaterializeFastForward()
        {
            var oldRec = MakeEligibleTrackingStationRecording(id: "rec-before-old", pid: 616);
            var newRec = MakeEligibleTrackingStationRecording(id: "rec-before-new", pid: 717);
            RecordingStore.AddCommittedInternal(oldRec);
            RecordingStore.AddCommittedInternal(newRec);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_before_endpoint",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId
                    }
                }
            });
            var selection = new TrackingStationGhostSelectionInfo(
                9004u,
                "Ghost: Before Superseded",
                0,
                oldRec.RecordingId,
                oldRec.StartUT,
                oldRec.EndUT,
                oldRec.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: oldRec.EndUT - 10,
                    chains: new Dictionary<uint, GhostChain>());
            TrackingStationGhostActionState materialize = FindState(
                TrackingStationGhostActionPresentation.BuildActionStates(context),
                TrackingStationGhostActionKind.Materialize);

            Assert.False(context.MaterializeEligible);
            Assert.False(context.MaterializeFastForwardEligible);
            Assert.Equal(
                GhostMapPresence.TrackingStationSpawnSkipSupersededByRelation,
                context.MaterializeReason);
            Assert.False(materialize.Enabled);
            Assert.Contains(
                GhostMapPresence.TrackingStationSpawnSkipSupersededByRelation,
                materialize.Reason);
        }

        [Fact]
        public void EvaluateMaterializeAtEndpoint_NoVesselSnapshot_ReturnsBlockedReason()
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-no-snapshot", pid: 818);
            rec.VesselSnapshot = null;

            var result = GhostTrackingStationSelection.EvaluateMaterializeAtEndpoint(rec);

            Assert.False(result.needsSpawn);
            Assert.Equal("no vessel snapshot", result.reason);
        }

        [Fact]
        public void EvaluateMaterializeAtEndpoint_SupersededRelation_ReturnsSupersededReason()
        {
            var oldRec = MakeEligibleTrackingStationRecording(id: "rec-endpoint-old", pid: 819);
            var newRec = MakeEligibleTrackingStationRecording(id: "rec-endpoint-new", pid: 820);
            RecordingStore.AddCommittedInternal(oldRec);
            RecordingStore.AddCommittedInternal(newRec);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_endpoint",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId
                    }
                }
            });

            var result = GhostTrackingStationSelection.EvaluateMaterializeAtEndpoint(oldRec);

            Assert.False(result.needsSpawn);
            Assert.Equal(
                GhostMapPresence.TrackingStationSpawnSkipSupersededByRelation,
                result.reason);
        }

        [Fact]
        public void BuildActionContext_WithExistingRealVessel_MarksRecordingAlreadyMaterialized()
        {
            var rec = MakeEligibleTrackingStationRecording(id: "rec-live", pid: 777);
            RecordingStore.AddCommittedInternal(rec);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == 777);
            var selection = new TrackingStationGhostSelectionInfo(
                7001u,
                "Ghost: Live",
                0,
                rec.RecordingId,
                rec.StartUT,
                rec.EndUT,
                rec.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: rec.EndUT + 1,
                    chains: new Dictionary<uint, GhostChain>());
            TrackingStationGhostActionState materialize = FindState(
                TrackingStationGhostActionPresentation.BuildActionStates(context),
                TrackingStationGhostActionKind.Materialize);

            Assert.True(context.AlreadyMaterialized);
            Assert.False(materialize.Enabled);
            Assert.Contains("already spawned", materialize.Reason);
        }

        [Fact]
        public void BuildActionContext_WhenRawIndexIsStale_ResolvesRecordingById()
        {
            var staleIndex = MakeEligibleTrackingStationRecording(id: "stale-index", pid: 111);
            staleIndex.ExplicitEndUT = 5000;
            var selected = MakeEligibleTrackingStationRecording(id: "selected-id", pid: 222);
            RecordingStore.AddCommittedInternal(staleIndex);
            RecordingStore.AddCommittedInternal(selected);
            var selection = new TrackingStationGhostSelectionInfo(
                7002u,
                "Ghost: Selected",
                0,
                selected.RecordingId,
                selected.StartUT,
                selected.EndUT,
                selected.TerminalStateValue,
                false,
                0u,
                hasRecording: true);

            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: true,
                    canFocus: true,
                    canSetTarget: true,
                    currentUT: selected.EndUT + 1,
                    chains: new Dictionary<uint, GhostChain>());

            Assert.Equal(1, context.RecordingIndex);
            Assert.True(context.HasRecording);
            Assert.True(context.MaterializeEligible);
        }

        private static TrackingStationGhostActionState FindState(
            TrackingStationGhostActionState[] states,
            TrackingStationGhostActionKind kind)
        {
            for (int i = 0; i < states.Length; i++)
                if (states[i].Kind == kind)
                    return states[i];

            throw new InvalidOperationException("Action state not found: " + kind);
        }

        private static Recording MakeEligibleTrackingStationRecording(
            string id = "rec-1",
            uint pid = 12345,
            string vesselName = "TestVessel")
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "Ship");
            snapshot.AddValue("name", vesselName);

            return new Recording
            {
                RecordingId = id,
                VesselName = vesselName,
                VesselPersistentId = pid,
                ExplicitStartUT = 1000,
                ExplicitEndUT = 2000,
                VesselSnapshot = snapshot,
                VesselSpawned = false,
                VesselDestroyed = false,
                PlaybackEnabled = true,
                LoopPlayback = false,
                ChainBranch = 0,
                ChildBranchPointId = null,
                IsDebris = false,
                SpawnedVesselPersistentId = 0,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Mun",
                TerminalOrbitSemiMajorAxis = 250000,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 1000, bodyName = "Mun", latitude = 1.0, longitude = 2.0, altitude = 15000 },
                    new TrajectoryPoint { ut = 2000, bodyName = "Mun", latitude = 1.0, longitude = 2.0, altitude = 15000 }
                }
            };
        }

        private sealed class FakeTrackingStation
        {
            private object selectedVessel;

            public FakeTrackingStation(object selectedVessel)
            {
                this.selectedVessel = selectedVessel;
            }

            public object SelectedForTesting => selectedVessel;

            public int SetVesselCalls { get; private set; }

            public int BuildVesselsListCalls { get; private set; }

            public void SetSelectedForTesting(object selected)
            {
                selectedVessel = selected;
            }

            public void SetVessel(object selected)
            {
                SetVesselCalls++;
                selectedVessel = selected;
            }

            private void buildVesselsList()
            {
                BuildVesselsListCalls++;
            }
        }

        private sealed class FakeTrackingStationWithSetVessel
        {
            private object selectedVessel;

            public FakeTrackingStationWithSetVessel(object selectedVessel)
            {
                this.selectedVessel = selectedVessel;
            }

            public bool SetVesselCalled { get; private set; }

            public object SelectedForTesting => selectedVessel;

            private void SetVessel(object vessel, bool keepFocus)
            {
                SetVesselCalled = true;
                throw new InvalidOperationException("TryClearSelectedVessel should not call SetVessel");
            }
        }

        private sealed class FakeTrackingStationWithTwoArgumentSetVessel
        {
            public object SelectedForTesting { get; private set; }
            public int TwoArgumentSetVesselCalls { get; private set; }
            public bool LastKeepFocus { get; private set; }

            public void SetVessel(object vessel, bool keepFocus)
            {
                TwoArgumentSetVesselCalls++;
                SelectedForTesting = vessel;
                LastKeepFocus = keepFocus;
            }
        }

        private sealed class FakeTrackingStationWithBothSetVesselOverloads
        {
            public object SelectedForTesting { get; private set; }
            public int OneArgumentSetVesselCalls { get; private set; }
            public int TwoArgumentSetVesselCalls { get; private set; }
            public bool LastKeepFocus { get; private set; }

            public void SetVessel(object vessel)
            {
                OneArgumentSetVesselCalls++;
                SelectedForTesting = vessel;
            }

            public void SetVessel(object vessel, bool keepFocus)
            {
                TwoArgumentSetVesselCalls++;
                SelectedForTesting = vessel;
                LastKeepFocus = keepFocus;
            }
        }

        private sealed class FakeTrackingStationWithThrowingBuildList
        {
            private void buildVesselsList()
            {
                throw new InvalidOperationException("stock rebuild failed");
            }
        }

        private sealed class FakeSelectedVessel
        {
            public readonly uint persistentId;

            public FakeSelectedVessel(uint persistentId)
            {
                this.persistentId = persistentId;
            }
        }
    }
}
