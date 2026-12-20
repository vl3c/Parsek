using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// One window's capture shift as the re-aim resolver applied it to the drawn capture
        /// conics: <see cref="Reaimed"/> false when the window fell back faithful (the recorded,
        /// unshifted arrival is drawn, so the shift is 0).
        /// </summary>
        internal struct DescentWindowShift
        {
            internal bool Reaimed;
            internal double Seconds;
        }

        /// <summary>
        /// The per-window CAPTURE SHIFT source of a parking-path descent-trigger unit (W1 landings
        /// PR A3, todo REAIM-PARKING-CAPTURE-SHIFT-PER-WINDOW, review R4). On the heliocentric parking
        /// path the resolver moves the capture / parking / deorbit conics by
        /// <c>newArrival - recordedArrival</c> of the window's own solved transfer, and by 0 when
        /// the window falls back faithful; the builder's <see cref="LoopUnit.CaptureShiftSeconds"/>
        /// is one geometric estimate for every window. The descent trigger, the loiter-gap clamps
        /// and the transfer member's deorbit head all time themselves off the shifted conic end,
        /// so each reads the shift of the window it is in from here, the same resolver entry that
        /// draws the window. Set only on an engaged parking-path descent unit
        /// (<c>MissionLoopUnitBuilder.BuildDescentCaptureShiftSource</c>); every other unit carries
        /// null and keeps the build value, byte-identical. Runtime-only, never persisted.
        /// </summary>
        internal sealed class DescentCaptureShiftSource
        {
            internal const int MaxLoggedWindows = 64;

            private readonly Func<long, DescentWindowShift> shiftForWindow;
            private readonly HashSet<long> loggedWindows = new HashSet<long>();

            internal DescentCaptureShiftSource(
                string memberId, double buildShiftSeconds, Func<long, DescentWindowShift> shiftForWindow)
            {
                MemberId = memberId;
                BuildShiftSeconds = buildShiftSeconds;
                this.shiftForWindow = shiftForWindow;
            }

            /// <summary>The transfer member's recording id (the re-aim cache's member id).</summary>
            internal string MemberId { get; }

            /// <summary>The builder's geometric capture shift (the unit's own value).</summary>
            internal double BuildShiftSeconds { get; }

            /// <summary>
            /// The capture shift window <paramref name="window"/> applied: the resolver entry's
            /// shift on a re-aimed window, 0 on a faithful one (a miss, a decline, a failed build,
            /// an ineligible member: each draws the recorded arrival). The build value for a
            /// negative window or a source with no answer function. A throwing or non-finite
            /// answer is faithful (0). One Verbose line per window names the applied value.
            /// </summary>
            internal double AppliedShiftSeconds(long window)
            {
                if (window < 0 || shiftForWindow == null)
                    return BuildShiftSeconds;
                DescentWindowShift answer;
                try
                {
                    answer = shiftForWindow(window);
                }
                catch (Exception)
                {
                    answer = default(DescentWindowShift);
                }
                double applied = answer.Reaimed
                    && !double.IsNaN(answer.Seconds) && !double.IsInfinity(answer.Seconds)
                        ? answer.Seconds
                        : 0.0;
                LogWindowOnce(window, applied, answer.Reaimed);
                return applied;
            }

            private void LogWindowOnce(long window, double applied, bool reaimed)
            {
                // A read inside a suppressed walk (the clock's inverse search) does not count as
                // logged, so the first visible read of the window still prints its line.
                if (ParsekLog.SuppressLogging || loggedWindows.Contains(window))
                    return;
                if (loggedWindows.Count >= MaxLoggedWindows)
                    loggedWindows.Clear();
                loggedWindows.Add(window);
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Verbose("ReaimDescent",
                    $"descent trigger window={window.ToString(ic)} member={MemberId ?? "?"} " +
                    $"appliedShift={applied.ToString("R", ic)}s ({(reaimed ? "reaimed" : "faithful")}) " +
                    $"buildShift={BuildShiftSeconds.ToString("R", ic)}s " +
                    "(the trigger and the loiter clamps time this window off its own shifted conic)");
            }
        }

        /// <summary>
        /// The capture shift the descent trigger reads for cycle <paramref name="cycleIndex"/>:
        /// the window's applied shift on a unit with a
        /// <see cref="LoopUnit.DescentCaptureShiftSource"/> (a parking-path descent unit), else
        /// <see cref="LoopUnit.CaptureShiftSeconds"/> (the direct path, where PR A's fence owns
        /// the value; a hand-built unit; a negative cycle). Every production DescentTrigger
        /// head / timing call site of a descent-trigger unit MUST pass this value (pinned by
        /// <c>DescentTriggerParkingWindowShiftTests</c>).
        /// </summary>
        internal static double ResolveDescentCaptureShiftSeconds(in LoopUnit unit, long cycleIndex)
        {
            if (!unit.HasDescentTrigger || cycleIndex < 0 || unit.DescentCaptureShiftSource == null)
                return unit.CaptureShiftSeconds;
            return unit.DescentCaptureShiftSource.AppliedShiftSeconds(cycleIndex);
        }

        /// <summary>
        /// The SHIFTED parking-conic end of cycle <paramref name="cycleIndex"/>: the builder's
        /// <see cref="LoopUnit.ParkingConicEndUT"/> (the destination loiter run end plus the build
        /// shift) moved to the window's applied shift. Bit-equal to the build value when the
        /// window applies the build shift, when the unit has no source, or for a negative cycle.
        /// </summary>
        internal static double ResolveDescentParkingConicEndUT(in LoopUnit unit, long cycleIndex)
        {
            double parkingConicEnd = unit.ParkingConicEndUT;
            if (cycleIndex < 0 || unit.DescentCaptureShiftSource == null || double.IsNaN(parkingConicEnd))
                return parkingConicEnd;
            double applied = ResolveDescentCaptureShiftSeconds(unit, cycleIndex);
            if (applied == unit.CaptureShiftSeconds)
                return parkingConicEnd;
            return parkingConicEnd - unit.CaptureShiftSeconds + applied;
        }

        /// <summary>
        /// The unit cycle at live UT <paramref name="liveUT"/> for a reader that holds a loop UT
        /// but not its cycle (the map lifecycles, the orbit-line patch, the polyline clamp), or -1
        /// when the unit carries no per-window shift (the cycle would not change the answer), the
        /// live UT is NaN or the span clock does not resolve. The same span clock every reader uses.
        /// </summary>
        internal static long ResolveDescentShiftCycleAt(in LoopUnit unit, double liveUT)
        {
            if (unit.DescentCaptureShiftSource == null || double.IsNaN(liveUT))
                return -1;
            return TryComputeUnitLoopUT(unit, liveUT, out _, out long cycle) ? cycle : -1;
        }
    }
}
