using System;
using System.IO;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Phase 5b (migration plan section 7, 5b) source gates for the polyline Driver walk re-scope:
    ///
    /// <para><b>Deleted and locked:</b> the walk's DIRECT deorbit-clock consumption. The Driver's I1
    /// deorbit-tail sweep now consumes the clock exclusively through the Phase-6
    /// <c>CrossMemberSeamStitcher</c> absorb APIs (<c>TryResolveTransferDeorbitTailHead</c> +
    /// <c>ResolveDeorbitTailLegHead</c>) - the stitcher owns that clock - so
    /// <c>GhostTrajectoryPolylineRenderer.cs</c> must never again name the raw
    /// <c>DescentTrigger.ResolveTransferLegHeadUT</c> / span-clock
    /// <c>TryResolveTransferDeorbitHeadForMember</c> helpers. Likewise the
    /// <c>GhostRenderReconciler.NoteIntent</c> write was removed from <c>ShadowRenderDriver.cs</c>
    /// (its store lost its last production reader at the Phase-8 unwiring).</para>
    ///
    /// <para><b>Retained and locked (the 5b fence):</b> the walk itself is the single draw host and the
    /// only renderer for the populations the spine does not enumerate (proto-less pid-0 recordings,
    /// StockConic Driver-direct bridge legs, the boundary-overlap secondary, the forward
    /// legs/arcs/bridges), the sole feeder of the KEPT ownership source
    /// (<c>drewNonOrbitalLegRecordings</c>, 8e S3b), and - since 5b - the host of the Tier-C
    /// rigid-seam-tangent evaluation at the owned descent draw. Deleting any of those regresses a real
    /// population. Mirrors <see cref="GhostOrbitLineCascadeDeleteGateTests"/>.</para>
    /// </summary>
    public class PolylineDriverWalkDeleteGateTests
    {
        private const string RendererPath = "Display/GhostTrajectoryPolylineRenderer.cs";
        private const string DriverPath = "MapRender/ShadowRenderDriver.cs";

        [Fact]
        public void DriverWalk_DirectDeorbitClockReads_StayDeleted()
        {
            // The walk must consume the deorbit clock through the stitcher absorb only. A direct
            // DescentTrigger / span-clock read re-couples the draw host to the clock the stitcher owns
            // (the Phase-3<->Phase-6 coupling the source gates forbid). The class is split into
            // partial files; the forbidden names stay forbidden in every one of them.
            string src = StripComments(ReadRendererClassSource());
            Assert.False(src.Contains("ResolveTransferLegHeadUT"),
                "Phase-5b gate: GhostTrajectoryPolylineRenderer.cs must not name "
                + "DescentTrigger.ResolveTransferLegHeadUT directly - route through "
                + "CrossMemberSeamStitcher.ResolveDeorbitTailLegHead (the stitcher owns the clock).");
            Assert.False(src.Contains("TryResolveTransferDeorbitHeadForMember"),
                "Phase-5b gate: GhostTrajectoryPolylineRenderer.cs must not name "
                + "GhostPlaybackLogic.TryResolveTransferDeorbitHeadForMember directly - route through "
                + "CrossMemberSeamStitcher.TryResolveTransferDeorbitTailHead (the stitcher owns the clock).");
        }

        [Fact]
        public void DriverWalk_ConsumesDeorbitClock_ThroughTheStitcherAbsorb()
        {
            // Positive pin: the I1 deorbit-tail sweep is RETAINED (the spine renders the promoted
            // DescentPhase only from the trigger onward; the Loiter-phase sweep has no spine equivalent)
            // and consumes the clock through the stitcher.
            string src = StripComments(ReadParsekSource(RendererPath));
            Assert.Contains("CrossMemberSeamStitcher.TryResolveTransferDeorbitTailHead(", src);
            Assert.Contains("CrossMemberSeamStitcher.ResolveDeorbitTailLegHead(", src);
        }

        [Fact]
        public void DriverWalk_ReadsTheGhostVisibilityGate_BeforeAnyDraw()
        {
            // Todo MAP-FORWARD-LINE-OF-LIVE-VESSEL: the walk-inclusion decision takes the shared
            // ghost-visibility answer, so a recording with no visible ghost reaches no leg, owned
            // TracedPath draw, forward run or leg-less entry; the forward run refuses a run whose
            // head member is hidden; FLIGHT reads its own suppression set.
            string src = StripComments(ReadParsekSource(RendererPath));
            int gate = src.IndexOf("ResolveMapLineHide(recordingIndex, rec)", StringComparison.Ordinal);
            int include = src.IndexOf("ghostVisible: ghostVisible,", StringComparison.Ordinal);
            int legless = src.IndexOf("leglessRunScratch.Add(", StringComparison.Ordinal);
            int owned = src.IndexOf("TracedPathTreatment.TryDrawOwnedLeg(", StringComparison.Ordinal);
            Assert.True(gate > 0, "the walk must resolve the ghost-visibility answer");
            Assert.True(include > gate, "the walk-inclusion decision must take that answer");
            Assert.True(legless > include && owned > include,
                "the gate must come before the leg-less entry and the owned TracedPath draw");
            Assert.Contains("FindRunMemberHoldingHead(chainRunMemberScratch, headUT, isMapLineShown)", src);
            // FLIGHT reads the engine's own skips, never the Tracking Station's parent hide.
            Assert.Contains("flightSuppressedIds = ComputeFlightPolylineSuppressedIds(RecordingStore.CommittedRecordings);", src);
            Assert.Contains("GhostMapPresence.ResolveMapLineGhostHideReasonNow(", src);
            Assert.Contains("scene == GameScenes.FLIGHT ? RefreshFlightSuppressedIds() : null", src);
        }

        // catches: the walk dropping the leg just flown again, so that nothing is painted between a burn's last
        // sample and the next orbit while the Director says the ghost is on that leg (FFL-57K 2026-12-26_0937).
        [Fact]
        public void DriverWalk_DrawsTheLegBeforeAGap()
        {
            string src = StripComments(ReadParsekSource(RendererPath));
            int leg = src.IndexOf("FindGapLeg(set.legs, headUT,", StringComparison.Ordinal);
            int gate = src.IndexOf("if (li != gapLeg && !ShouldDrawLegAtHeadUT(", StringComparison.Ordinal);
            int draw = src.IndexOf("pendingDraws.Add(", StringComparison.Ordinal);
            Assert.True(leg >= 0 && gate > leg && draw > gate);
        }

        [Fact]
        public void DriverWalk_RetainedFallbackMechanisms_StayWired()
        {
            // The 5b fence: the walk is the SOLE feeder of the kept ownership source (8e S3b) and the
            // dispatch host of the owned TracedPath draw; the Tier-C tangent-seam raise is wired at the
            // owned descent draw. Deleting any of these regresses a real population / the 5b wiring.
            string src = StripComments(ReadParsekSource(RendererPath));
            Assert.Contains("drewNonOrbitalLegRecordings.Add(rec.RecordingId);", src);
            Assert.Contains("TracedPathTreatment.TryDrawOwnedLeg(", src);
            Assert.Contains("EvaluateDescentSeamTangents(", src);
            Assert.Contains("ShouldEvaluateTangentSeamAtDraw(", src);
        }

        [Fact]
        public void DriverWalk_HeadPublish_IsWiredAfterTheHeadClips_AndOwnsNothing()
        {
            // Map icons step 5: the decide pass publishes each primary leg's head after the head
            // clips (so it reads the drawn range) and before the draw handoff, cleared at the top
            // of every LateUpdate. The publish only reads: drewNonOrbitalLegRecordings stays the
            // sole ownership source (published on an actual draw) and no line-intent stamp site
            // is added (Appendix A of design-map-ts-render-architecture.md).
            string all = StripComments(ReadRendererClassSource());
            int clips = all.IndexOf("ApplyHeadLegClips();", StringComparison.Ordinal);
            int publish = all.IndexOf("PublishPolylineHeads(drawFrame);", StringComparison.Ordinal);
            int handoff = all.IndexOf("pendingDrawsFrame = drawFrame;", StringComparison.Ordinal);
            Assert.True(clips >= 0 && clips < publish && publish < handoff,
                "PublishPolylineHeads must run after ApplyHeadLegClips and before the draw handoff");
            Assert.Contains("ClearPublishedHeads();", all);

            string publishFile = StripComments(ReadParsekSource(
                "Display/" + GhostTrajectoryPolylineRendererSourceFiles.HeadPublish));
            Assert.DoesNotContain("drewNonOrbitalLegRecordings", publishFile);
            Assert.DoesNotContain("RecordLineIntent", publishFile);
            Assert.DoesNotContain("MapRenderTrace.", publishFile);

            // The draw's anchor and the published head share one slerp-fraction rule.
            Assert.Contains("PolylineHeadMath.AnchorSlerpFraction(", all);
            Assert.Contains("PolylineHeadMath.AnchorSlerpFraction(", publishFile);
        }

        [Fact]
        public void ShadowRenderDriver_NoteIntentWrite_StaysDeleted()
        {
            // The reconciler store lost its last production reader at the Phase-8 unwiring; the
            // NoteIntent write was removed at 5b. The reconciler TYPE + its pure predicates stay
            // (exercised by GhostRenderReconcilerTests), but the driver must not repopulate the store.
            string src = StripComments(ReadParsekSource(DriverPath));
            Assert.False(src.Contains("NoteIntent"),
                "Phase-5b gate: ShadowRenderDriver.cs must not write GhostRenderReconciler.NoteIntent - "
                + "the store has no production reader (Phase-8 unwiring; the RenderParityOracle is the "
                + "sole acceptance axis).");
        }

        // ---- helpers (mirror GhostOrbitLineCascadeDeleteGateTests) ----

        // The whole GhostTrajectoryPolylineRenderer partial class (the main file, which holds the
        // Driver walk the positive pins read, plus every area file) as one text.
        private static string ReadRendererClassSource()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string mainPath = Path.Combine(
                root, "Source", "Parsek", RendererPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(mainPath))
                mainPath = Path.Combine(root, "Parsek", RendererPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(mainPath), "Source file not found at " + mainPath);
            return SourceScanText.StripCSharpComments(GhostTrajectoryPolylineRendererSourceFiles.ReadAll(Path.GetDirectoryName(mainPath)));
        }

        private static string ReadParsekSource(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(
                root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                path = Path.Combine(root, "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Source file not found at " + path);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        // Strip line comments so the in-code fence notes (which name the deleted symbols on purpose,
        // as pointers) do not trip the forbidden-token scan.
        private static string StripComments(string source)
        {
            var sb = new StringBuilder(source.Length);
            foreach (string line in source.Split('\n'))
            {
                int idx = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(idx >= 0 ? line.Substring(0, idx) : line);
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
