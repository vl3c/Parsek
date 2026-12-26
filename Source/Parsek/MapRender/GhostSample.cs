namespace Parsek.MapRender
{
    /// <summary>
    /// The pure output of <c>ChainSampler.Sample(chain, liveUT)</c> (design §6.3 / §6.10): what the
    /// ghost is doing at a given live UT, after the span clock has mapped live UT → assembled-chain
    /// UT and the chain has been classified.
    ///
    /// World-space position / orbit-line geometry are NOT resolved here — they are produced
    /// downstream by the scene/treatment from (FrameBodyName, the segment's payload, DriveUT) at draw
    /// time, so the sampler stays free of KSP world-space. The conic (when present) is reachable via
    /// <see cref="Segment"/>.Payload.Conic.
    /// </summary>
    internal readonly struct GhostSample
    {
        internal Coverage Coverage { get; }
        /// <summary>Valid only when <see cref="Coverage"/> == InSegment.</summary>
        internal RenderSegment Segment { get; }
        /// <summary>Index into the chain's segments, or -1.</summary>
        internal int SegmentIndex { get; }
        /// <summary>The active treatment (Segment.Treatment when InSegment, else None).</summary>
        internal Treatment Treatment { get; }
        /// <summary>Body frame of the active segment (null when not InSegment).</summary>
        internal string FrameBodyName { get; }
        /// <summary>Assembled-chain UT to drive the icon/conic at for this sample.</summary>
        internal double DriveUT { get; }
        /// <summary>Where the gap begins: the end of the segment before it, or the window's start when there is
        /// none. NaN when not InInteriorGap.</summary>
        internal double GapStartUT { get; }
        /// <summary>In a gap, the coast under way that the chain leaves out
        /// (<see cref="GhostRenderChain.LeftOutCoasts"/>); a default segment when there is none.</summary>
        internal RenderSegment LeftOutCoast { get; }

        /// <summary>In a gap, the part of the flight it begins after; its treatment is None when nothing
        /// comes first, or nothing after it.</summary>
        internal RenderSegment BeforeGap { get; }

        /// <summary>Is the orbit or path this sample stands for the one the ship is on, and not one held over a gap?</summary>
        internal bool HasOwnGeometry => Coverage == Coverage.InSegment || LeftOutCoast.Payload.HasConic;

        private GhostSample(
            Coverage coverage, RenderSegment segment, int segmentIndex,
            Treatment treatment, string frameBodyName, double driveUT, double gapStartUT = double.NaN,
            RenderSegment leftOutCoast = default(RenderSegment), RenderSegment beforeGap = default(RenderSegment))
        {
            Coverage = coverage;
            Segment = segment;
            SegmentIndex = segmentIndex;
            Treatment = treatment;
            FrameBodyName = frameBodyName;
            DriveUT = driveUT;
            GapStartUT = gapStartUT;
            LeftOutCoast = leftOutCoast;
            BeforeGap = beforeGap;
        }

        internal static GhostSample InSegment(RenderSegment segment, int index, double driveUT)
            => new GhostSample(Coverage.InSegment, segment, index, segment.Treatment, segment.FrameBodyName, driveUT);

        /// <summary>Mid-chain gap (e.g. a flexible SOI seam the clock landed inside). The director holds the
        /// last intent, a conic only when it runs up to <paramref name="gapStartUT"/>, and drives
        /// <paramref name="leftOutCoast"/> where the ship is on one. With nothing to hold it draws
        /// <paramref name="beforeGap"/> when that is a flown leg.</summary>
        internal static GhostSample Gap(
            double driveUT, double gapStartUT, RenderSegment leftOutCoast = default(RenderSegment),
            RenderSegment beforeGap = default(RenderSegment))
            => new GhostSample(
                Coverage.InInteriorGap, default(RenderSegment), -1, Treatment.None, null, driveUT, gapStartUT, leftOutCoast, beforeGap);

        /// <summary>Before launch / past end / inter-cycle tail. The director renders nothing.</summary>
        internal static GhostSample Outside()
            => new GhostSample(Coverage.OutsideWindow, default(RenderSegment), -1, Treatment.None, null, 0.0);
    }
}
