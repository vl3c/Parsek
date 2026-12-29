namespace Parsek.MapRender
{
    /// <summary>
    /// Phase 3 (design §6.4): the single owner of the Parsek-side render decision. Pure function
    /// <c>(sample, priorIntent) → intent</c>; the scene driver holds the per-instance prior-intent
    /// map (keyed by committed index + <see cref="GhostRenderChain.InstanceKey"/>), which is also
    /// where overlap-instance distinctness lives — so two self-overlap instances of one recording
    /// decide independently (design §10.8).
    ///
    /// What this owns: which treatment is active, visibility, the drive-UT, and the gap-hold-vs-retire
    /// choice. Exactly one <see cref="Treatment"/> is emitted per call, which structurally prevents
    /// the polyline/orbit double-draw class.
    ///
    /// What this does NOT own (kept out deliberately):
    ///  - KSP's internal line.active toggling: the StockConic surface stays a MANAGED contract; the
    ///    treatment re-asserts intent each frame and the reconciler flags residual blinks (§6.5).
    ///  - The make-before-break SWAP EXECUTION: when the treatment changes between frames, the SCENE
    ///    must place the incoming surface before tearing down the outgoing one. Whether that needs a
    ///    bounded one-frame settle depends on KSP proto-vessel orbit re-seed latency (open question
    ///    §15.1, to resolve in-game) — so it is a parameterized scene concern, NOT a value guessed here.
    /// </summary>
    internal static class GhostRenderDirector
    {
        internal static GhostRenderIntent Decide(GhostSample sample, GhostRenderIntent priorIntent, string label)
        {
            switch (sample.Coverage)
            {
                case Coverage.InSegment:
                    return Drawn(sample.Segment, sample.Treatment, sample.DriveUT, label);

                case Coverage.InInteriorGap:
                    // A coast whose orbit dips under the ground is in no segment, for hours (FIX #27), and has no
                    // samples in a gap: its own orbit is all there is to draw. A held traced leg stays, as it is
                    // the flown path into that coast and is drawn on over it to the next one. At the end of the
                    // flight there is no next one (BeforeGap is empty), and the line would end where the coast begins.
                    if (sample.LeftOutCoast.Payload.HasConic
                        && !(priorIntent.Visible && priorIntent.Treatment == Treatment.TracedPath
                            && sample.BeforeGap.Treatment != Treatment.None))
                        return Drawn(sample.LeftOutCoast, Treatment.StockConic, sample.DriveUT, label);
                    // Hold the last intent: no blink, no retire, no icon jump.
                    if (priorIntent.Visible && !IsPartTheShipHasLeft(sample, priorIntent))
                        return priorIntent;
                    // No frame fell on the flown leg before the gap (fast warp, a jump, a scene load): it is
                    // drawn as if one had, or the map shows no line at all here. An orbit before the gap is
                    // not: the ship can have left it for hours.
                    return sample.BeforeGap.Treatment == Treatment.TracedPath
                        ? Drawn(sample.BeforeGap, sample.BeforeGap.Treatment, sample.BeforeGap.EndUT, label)
                        : GhostRenderIntent.Hidden(label);

                default: // OutsideWindow → pre-launch / past end / inter-cycle tail → render nothing
                    return GhostRenderIntent.Hidden(label);
            }
        }

        private static GhostRenderIntent Drawn(RenderSegment segment, Treatment treatment, double driveUT, string label)
            => new GhostRenderIntent(
                visible: true,
                treatment: treatment,
                driveUT: driveUT,
                frameBodyName: segment.FrameBodyName,
                payload: segment.Payload,
                label: label,
                segmentEndUT: segment.EndUT);

        /// <summary>
        /// PURE: is the held part another one than the ship was on when the gap began? The clock can come
        /// into a gap past the part flown before it, by a jump or a frame of fast warp. That part is not the
        /// ship's any more, so it is not held; a traced leg only when the leg before the gap can be drawn for it. The segment
        /// before a gap at the start of a recording is the last one of the recording before, whose end is a
        /// sample away at most.
        /// </summary>
        private static bool IsPartTheShipHasLeft(GhostSample gap, GhostRenderIntent held)
            => (held.Treatment == Treatment.StockConic || gap.BeforeGap.Treatment == Treatment.TracedPath)
                && !(System.Math.Abs(held.SegmentEndUT - gap.GapStartUT) <= ProximityRateSelector.MidInterval);

        /// <summary>
        /// Phase 3 (migration plan §5): the typed-spine entry point. Samples a <see cref="PhaseChain"/>
        /// (via <see cref="ChainSampler.Sample(PhaseChain, double, GhostPlaybackLogic.LoopUnitSet)"/>) and
        /// runs the SAME three-case <see cref="Decide(GhostSample, GhostRenderIntent, string)"/> the legacy
        /// chain spine runs. ADDITIVE — it does not change the existing
        /// <see cref="GhostRenderChain"/>-fed sampler/director path (the flag-OFF spine). Because the
        /// sampler projects the matched phase to the same <see cref="GhostSample"/> the assembler chain
        /// produced (Phase-2 byte-parity), the emitted <see cref="GhostRenderIntent"/> is identical to the
        /// legacy spine's for the same geometry.
        ///
        /// <para><b>Test/parity convenience overload — NOT the production call path.</b>
        /// <see cref="ShadowRenderDriver.RunFrame"/> inlines the equivalent
        /// <see cref="ChainSampler.Sample(PhaseChain, double, GhostPlaybackLogic.LoopUnitSet)"/> +
        /// <see cref="Decide(GhostSample, GhostRenderIntent, string)"/> pair itself, because it needs the
        /// intermediate <see cref="GhostSample"/> afterward for the per-active-segment re-aim skip
        /// (<c>sample.Coverage == Coverage.InSegment</c>), which this overload hides. This convenience form
        /// keeps the typed-spine sampler+director composition addressable in one call for the headless
        /// parity sweep (<c>PhaseSpineParityTests</c>); it is behaviorally identical to the inlined pair.</para>
        /// </summary>
        internal static GhostRenderIntent Decide(
            PhaseChain chain, double liveUT, GhostPlaybackLogic.LoopUnitSet units,
            GhostRenderIntent priorIntent, string label)
        {
            GhostSample sample = ChainSampler.Sample(chain, liveUT, units);
            return Decide(sample, priorIntent, label);
        }
    }
}
