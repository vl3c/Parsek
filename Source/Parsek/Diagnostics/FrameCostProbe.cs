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
    }

    /// <summary>
    /// Automation-only per-frame timer for three Parsek passes, read by the <c>FrameProbe</c>
    /// seam verb (map icons plan step 12, the cost check). Each pass is wrapped as
    /// <c>long t0 = FrameCostProbe.Begin(); ...; FrameCostProbe.End(section, t0);</c>.
    ///
    /// <para><b>Unarmed cost.</b> <see cref="Begin"/> reads one static bool and returns 0;
    /// <see cref="End"/> returns on <c>t0 == 0</c>. No allocation, armed or not: the
    /// accumulators are fixed arrays.</para>
    ///
    /// <para><b>Frames.</b> <see cref="End"/> adds into the current frame's accumulator; the
    /// verb's applier calls <see cref="TakeFrame"/> once per frame, which copies and zeroes it.
    /// A sample therefore holds everything timed between two applier polls (one frame while
    /// the seam polls every frame).</para>
    /// </summary>
    internal static class FrameCostProbe
    {
        internal const int SectionCount = 3;

        /// <summary>True while a FrameProbe window is open. Set only by
        /// <see cref="Arm"/> / <see cref="Disarm"/>.</summary>
        internal static bool Armed;

        private static readonly long[] frameTicks = new long[SectionCount];
        private static readonly int[] frameCalls = new int[SectionCount];

        /// <summary>The start timestamp of one timed section, or 0 when unarmed.</summary>
        internal static long Begin()
        {
            return Armed ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        }

        /// <summary>Adds the time since <paramref name="t0"/> to <paramref name="section"/>'s
        /// accumulator for this frame. A no-op when <paramref name="t0"/> is 0 (unarmed).</summary>
        internal static void End(FrameCostSection section, long t0)
        {
            if (t0 == 0L) return;
            int i = (int)section;
            if (i < 0 || i >= SectionCount) return;
            frameTicks[i] += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            frameCalls[i]++;
        }

        /// <summary>Opens a window: clears the accumulators and arms the timers.</summary>
        internal static void Arm()
        {
            ClearFrame();
            Armed = true;
        }

        /// <summary>Closes the window: disarms the timers and clears the accumulators.</summary>
        internal static void Disarm()
        {
            Armed = false;
            ClearFrame();
        }

        /// <summary>Copies the current frame's per-section milliseconds and entry counts into
        /// the caller's arrays (length <see cref="SectionCount"/>) and zeroes them.</summary>
        internal static void TakeFrame(double[] msOut, int[] callsOut)
        {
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
