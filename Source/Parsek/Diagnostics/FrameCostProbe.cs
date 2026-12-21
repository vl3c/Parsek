namespace Parsek
{
    /// <summary>A Parsek pass whose per-frame cost <see cref="FrameCostProbe"/> times.</summary>
    internal enum FrameCostSection
    {
        /// <summary>The map presence drive (<c>MapViewScene.DriveMapPresence</c> in FLIGHT).</summary>
        Presence = 0,

        /// <summary>The map-render Director (<c>ShadowRenderDriver.RunFrame</c>, FLIGHT and the
        /// Tracking Station).</summary>
        Director = 1,

        /// <summary>The map icons placement pass (<c>GhostIconPlacementPass.RunPass</c>).</summary>
        Placement = 2,

        /// <summary>The icon drive Prefix on stock <c>OrbitDriver.updateFromParameters(bool)</c>
        /// (<c>GhostOrbitIconDrivePatch</c>): every vessel's orbit driver, every physics tick.</summary>
        IconDrive = 3,

        /// <summary>The orbit line Postfix on stock <c>OrbitRendererBase.LateUpdate</c>
        /// (<c>GhostOrbitLinePatch</c>): every orbit renderer, every frame.</summary>
        OrbitLine = 4,

        /// <summary>The orbit arc Prefix on stock <c>OrbitRendererBase.UpdateSpline</c>
        /// (<c>GhostOrbitArcPatch</c>): every orbit renderer stock redraws.</summary>
        OrbitArc = 5,

        /// <summary>The small per-vessel patches on ghost map vessels: <c>Vessel.CheckKill</c>,
        /// <c>Vessel.updateSituation</c>, <c>OrbitDriver.CheckDominantBody</c>,
        /// <c>OrbitRendererBase.SplineOpacityUpdate</c> and <c>OrbitRenderer.OrbitCast</c>; and the
        /// recorders' hook on <c>VesselPrecalculate.CalculatePhysicsStats</c>
        /// (<c>PhysicsFramePatch</c>, every vessel every physics tick), which includes the active
        /// recorder's own sampling while a recording runs.</summary>
        VesselPatches = 6,
    }

    /// <summary>
    /// Automation-only per-frame timer for Parsek passes and for the Parsek code that runs inside
    /// stock per-vessel loops through Harmony patches, read by the <c>FrameProbe</c> seam verb
    /// (map icons plan step 12, the cost check; todo MAP-ICON-FRAME-COST). Each timed body is
    /// wrapped as <c>long t0 = FrameCostProbe.Begin(); ...; FrameCostProbe.End(section, t0);</c>
    /// (a patch body in a try / finally).
    ///
    /// <para><b>Unarmed cost.</b> <see cref="Begin"/> reads one static bool and returns 0;
    /// <see cref="End"/> returns on <c>t0 == 0</c>. No allocation, armed or not: the
    /// accumulators are fixed arrays.</para>
    ///
    /// <para><b>Self time.</b> A section timed inside another (an icon drive Prefix stock runs
    /// while the presence drive builds a map vessel) is charged to the inner section only: the
    /// outer section's time excludes it, so the sections of one frame add up without counting a
    /// millisecond twice. The open sections are a fixed stack of <see cref="MaxDepth"/>; a
    /// section opened past it is timed whole and nests nothing. An <see cref="End"/> finds its
    /// own <see cref="Begin"/> by the start stamp, so a section whose <see cref="End"/> was
    /// skipped (an exception between the two) is closed with the next outer one, and
    /// <see cref="TakeFrame"/> empties the stack once a frame.</para>
    ///
    /// <para><b>Frames.</b> <see cref="End"/> adds into the current frame's accumulator; the
    /// verb's applier calls <see cref="TakeFrame"/> once per frame, which copies and zeroes it.
    /// A sample therefore holds everything timed between two applier polls (one frame while
    /// the seam polls every frame).</para>
    /// </summary>
    internal static class FrameCostProbe
    {
        internal const int SectionCount = 7;

        /// <summary>The deepest nesting the self-time stack tracks.</summary>
        internal const int MaxDepth = 16;

        /// <summary>True while a FrameProbe window is open. Set only by
        /// <see cref="Arm"/> / <see cref="Disarm"/>.</summary>
        internal static bool Armed;

        private static readonly long[] frameTicks = new long[SectionCount];
        private static readonly int[] frameCalls = new int[SectionCount];

        // The open sections, innermost last: each one's start stamp and the time of the sections
        // closed inside it so far.
        private static readonly long[] openStart = new long[MaxDepth];
        private static readonly long[] openChildTicks = new long[MaxDepth];
        private static int openDepth;

        /// <summary>The start timestamp of one timed section, or 0 when unarmed.</summary>
        internal static long Begin()
        {
            if (!Armed) return 0L;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (t0 == 0L) t0 = 1L;
            if (openDepth < MaxDepth)
            {
                openStart[openDepth] = t0;
                openChildTicks[openDepth] = 0L;
                openDepth++;
            }
            return t0;
        }

        /// <summary>Adds the time since <paramref name="t0"/>, less the sections closed inside
        /// it, to <paramref name="section"/>'s accumulator for this frame. A no-op when
        /// <paramref name="t0"/> is 0 (unarmed).</summary>
        internal static void End(FrameCostSection section, long t0)
        {
            if (t0 == 0L) return;
            int i = (int)section;
            if (i < 0 || i >= SectionCount) return;
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (elapsed < 0L) elapsed = 0L;
            long self = elapsed;
            int slot = FindOpen(t0);
            if (slot >= 0)
            {
                self = elapsed - openChildTicks[slot];
                if (self < 0L) self = 0L;
                openDepth = slot;
                if (slot > 0)
                    openChildTicks[slot - 1] += elapsed;
            }
            frameTicks[i] += self;
            frameCalls[i]++;
        }

        // The innermost open section started at t0, or -1 (opened past MaxDepth, or a window
        // armed after its Begin).
        private static int FindOpen(long t0)
        {
            for (int d = openDepth - 1; d >= 0; d--)
            {
                if (openStart[d] == t0)
                    return d;
            }
            return -1;
        }

        /// <summary>Opens a window: clears the accumulators and arms the timers.</summary>
        internal static void Arm()
        {
            ClearFrame();
            openDepth = 0;
            Armed = true;
        }

        /// <summary>Closes the window: disarms the timers and clears the accumulators.</summary>
        internal static void Disarm()
        {
            Armed = false;
            ClearFrame();
            openDepth = 0;
        }

        /// <summary>Copies the current frame's per-section milliseconds and entry counts into
        /// the caller's arrays (length <see cref="SectionCount"/>) and zeroes them. The applier
        /// polls between timed sections, so no section is open here; the open stack is emptied
        /// too, which drops any section left open by a skipped <see cref="End"/>.</summary>
        internal static void TakeFrame(double[] msOut, int[] callsOut)
        {
            openDepth = 0;
            double msPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int i = 0; i < SectionCount; i++)
            {
                if (msOut != null && i < msOut.Length) msOut[i] = frameTicks[i] * msPerTick;
                if (callsOut != null && i < callsOut.Length) callsOut[i] = frameCalls[i];
                frameTicks[i] = 0L;
                frameCalls[i] = 0;
            }
        }

        private static void ClearFrame()
        {
            for (int i = 0; i < SectionCount; i++)
            {
                frameTicks[i] = 0L;
                frameCalls[i] = 0;
            }
        }
    }
}
