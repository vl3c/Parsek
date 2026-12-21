namespace Parsek
{
    /// <summary>
    /// A whole stock KSP method <see cref="StockCostProbe"/> times while a FrameProbe window is
    /// open (todo MAP-ICON-FRAME-COST, third round). The first <see cref="StockCostProbe.EntryCount"/>
    /// are Unity entry points (a Unity message stock's engine calls, never another timed method),
    /// so their times never overlap; the next four run INSIDE one of them; the last four are
    /// once-a-frame singletons with no vessel. Order is the <c>frameprobe</c> line's order.
    /// </summary>
    internal enum StockCostTimer
    {
        /// <summary><c>OrbitRendererBase.LateUpdate()</c>: one orbit renderer a frame (the line
        /// draw and the map icon update, see <see cref="DrawOrbit"/> and <see cref="NodeUpdate"/>).</summary>
        OrbitRenderer = 0,

        /// <summary><c>Vessel.Update()</c>.</summary>
        VesselUpdate = 1,

        /// <summary><c>Vessel.LateUpdate()</c>.</summary>
        VesselLateUpdate = 2,

        /// <summary><c>Vessel.FixedUpdate()</c>, every physics tick.</summary>
        VesselFixedUpdate = 3,

        /// <summary><c>VesselPrecalculate.FixedUpdate()</c> (= <c>MainPhysics(true)</c>), every
        /// physics tick.</summary>
        PrecalcFixed = 4,

        /// <summary><c>VesselPrecalculate.Update()</c>.</summary>
        PrecalcUpdate = 5,

        /// <summary><c>OrbitDriver.FixedUpdate()</c>, every physics tick.</summary>
        OrbitDriverFixed = 6,

        /// <summary><c>OrbitRenderer.DrawOrbit(DrawMode)</c>, inside <see cref="OrbitRenderer"/>.</summary>
        DrawOrbit = 7,

        /// <summary><c>OrbitRendererBase.UpdateSpline()</c>, inside <see cref="DrawOrbit"/>.</summary>
        UpdateSpline = 8,

        /// <summary><c>MapNode.NodeUpdate()</c>, inside <see cref="OrbitRenderer"/> (its node draw).</summary>
        NodeUpdate = 9,

        /// <summary><c>OrbitDriver.updateFromParameters(bool)</c>, inside
        /// <see cref="PrecalcFixed"/> or <see cref="OrbitDriverFixed"/> (and Parsek's presence drive).</summary>
        UpdateFromParams = 10,

        /// <summary><c>MapView.UpdateMap(bool)</c>, once a frame: walks every orbit driver.</summary>
        MapUpdate = 11,

        /// <summary><c>MapNode.MoveAwayFromEachOthers()</c>, once a frame: the caption spread.</summary>
        MapNodeSpread = 12,

        /// <summary><c>FloatingOrigin.FixedUpdate()</c>, every physics tick: an origin shift
        /// moves every vessel.</summary>
        FloatingOrigin = 13,

        /// <summary><c>UnityEngine.UI.CanvasUpdateRegistry.PerformUpdate()</c>, once a frame:
        /// every UI layout and graphic rebuild (the map icons' canvas included).</summary>
        CanvasUpdate = 14,
    }

    /// <summary>
    /// Automation-only accumulator for the stock-cost timers of a FrameProbe window (todo
    /// MAP-ICON-FRAME-COST, third round): the Harmony timing patches
    /// <c>StockCostTimers</c> puts on the <see cref="StockCostTimer"/> methods for the window
    /// call <see cref="Record"/> once per timed call with the call's start stamp and whether its
    /// instance belongs to a ghost map vessel.
    ///
    /// <para><b>Inclusive time.</b> Each timer is the WHOLE stock method, everything it calls
    /// included: Parsek's own Harmony patch bodies on it (already timed as self time in
    /// <see cref="FrameCostProbe"/>) and any other timed stock method it calls (the inner
    /// timers <see cref="StockCostTimer.DrawOrbit"/> .. <see cref="StockCostTimer.UpdateFromParams"/>
    /// are parts of an entry timer, never added to it). Only the entry timers are summed
    /// (<c>stkEntry*</c>).</para>
    ///
    /// <para><b>Buckets.</b> Every timed call adds to the <c>All</c> bucket (every instance:
    /// body orbit renderers and nodes included); a call whose instance is a ghost map vessel's
    /// (or its orbit driver's, renderer's, node's or precalculate's) adds to the <c>Ghost</c>
    /// bucket as well. The singletons have no ghost bucket.</para>
    ///
    /// <para><b>Window.</b> Totals run over the whole window; <see cref="Arm"/> and
    /// <see cref="ClearTotals"/> zero them, <see cref="Disarm"/> stops recording. No
    /// allocation: the accumulators are fixed arrays.</para>
    /// </summary>
    internal static class StockCostProbe
    {
        internal const int TimerCount = 15;

        /// <summary>The Unity entry timers, never nested in each other: 0 .. EntryCount-1.</summary>
        internal const int EntryCount = 7;

        /// <summary>The timers with a ghost bucket (a per-vessel instance): 0 .. PerVesselCount-1.</summary>
        internal const int PerVesselCount = 11;

        /// <summary>Each timer's name in the line's keys (<c>stk&lt;Name&gt;GhostMsAvg</c> ...).</summary>
        internal static readonly string[] Names =
        {
            "OrbitRenderer", "VesselUpdate", "VesselLateUpdate", "VesselFixedUpdate",
            "PrecalcFixed", "PrecalcUpdate", "OrbitDriverFixed",
            "DrawOrbit", "UpdateSpline", "NodeUpdate", "UpdateFromParams",
            "MapUpdate", "MapNodeSpread", "FloatingOrigin", "CanvasUpdate",
        };

        /// <summary>True while a window records. Set only by <see cref="Arm"/> / <see cref="Disarm"/>.</summary>
        internal static bool Armed;

        private static readonly long[] ghostTicks = new long[TimerCount];
        private static readonly long[] allTicks = new long[TimerCount];
        private static readonly long[] ghostCalls = new long[TimerCount];
        private static readonly long[] allCalls = new long[TimerCount];
        private static readonly bool[] timerOn = new bool[TimerCount];

        /// <summary>A start stamp for one timed call (never 0).</summary>
        internal static long Stamp()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            return t0 == 0L ? 1L : t0;
        }

        /// <summary>Adds the time since <paramref name="t0"/> to the timer's All bucket and,
        /// when <paramref name="ghost"/>, to its Ghost bucket. A no-op unarmed or for
        /// <paramref name="t0"/> 0.</summary>
        internal static void Record(StockCostTimer timer, long t0, bool ghost)
        {
            if (!Armed || t0 == 0L) return;
            int i = (int)timer;
            if (i < 0 || i >= TimerCount) return;
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (elapsed < 0L) elapsed = 0L;
            allTicks[i] += elapsed;
            allCalls[i]++;
            if (ghost && i < PerVesselCount)
            {
                ghostTicks[i] += elapsed;
                ghostCalls[i]++;
            }
        }

        /// <summary>Marks whether the timer's patch went on for this window (a timer that did
        /// not prints <c>n/a</c>).</summary>
        internal static void SetTimerOn(StockCostTimer timer, bool on)
        {
            int i = (int)timer;
            if (i >= 0 && i < TimerCount) timerOn[i] = on;
        }

        internal static bool IsTimerOn(StockCostTimer timer)
        {
            int i = (int)timer;
            return i >= 0 && i < TimerCount && timerOn[i];
        }

        /// <summary>Opens a window: zeroes the totals and records from now on.</summary>
        internal static void Arm()
        {
            ClearTotals();
            Armed = true;
        }

        /// <summary>Closes the window: stops recording, zeroes the totals and the on flags.</summary>
        internal static void Disarm()
        {
            Armed = false;
            ClearTotals();
            for (int i = 0; i < TimerCount; i++) timerOn[i] = false;
        }

        /// <summary>Zeroes the totals (the window's discarded first frame).</summary>
        internal static void ClearTotals()
        {
            for (int i = 0; i < TimerCount; i++)
            {
                ghostTicks[i] = 0L;
                allTicks[i] = 0L;
                ghostCalls[i] = 0L;
                allCalls[i] = 0L;
            }
        }

        /// <summary>Copies the window's totals so far into a new <see cref="StockCostTotals"/>.</summary>
        internal static StockCostTotals Snapshot()
        {
            var t = new StockCostTotals();
            double msPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int i = 0; i < TimerCount; i++)
            {
                t.On[i] = timerOn[i];
                t.GhostMs[i] = ghostTicks[i] * msPerTick;
                t.AllMs[i] = allTicks[i] * msPerTick;
                t.GhostCalls[i] = ghostCalls[i];
                t.AllCalls[i] = allCalls[i];
            }
            return t;
        }
    }

    /// <summary>One window's stock-cost totals, indexed by <see cref="StockCostTimer"/>.</summary>
    internal sealed class StockCostTotals
    {
        internal readonly bool[] On = new bool[StockCostProbe.TimerCount];
        internal readonly double[] GhostMs = new double[StockCostProbe.TimerCount];
        internal readonly double[] AllMs = new double[StockCostProbe.TimerCount];
        internal readonly long[] GhostCalls = new long[StockCostProbe.TimerCount];
        internal readonly long[] AllCalls = new long[StockCostProbe.TimerCount];
    }
}
