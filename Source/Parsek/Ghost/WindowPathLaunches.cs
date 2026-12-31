using System;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The launches and the clock of a flight between planets whose every window flies a path of its own
    /// (<see cref="WindowPaths"/>, rule G7 of docs/dev/route-and-loop-rules.md): window N leaves some days before
    /// or after its even step and takes a little shorter or longer than recorded.
    ///
    /// <para>One launch plays the recording from its start, the early launch
    /// (<see cref="GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds"/>) waited out before the edge of the
    /// launch planet's space as on every other unit. A longer way stands the loop time still on the last second
    /// of the leg that ends at the target while the ship flies it on
    /// (<see cref="GhostPlaybackLogic.AimedArrivalStandSeconds"/>), a shorter one goes over the recorded time
    /// between its own arrival and the recorded one. What the target still has to turn is waited at its edge as
    /// before, or flown too where the window's path arrives later. The room the paths were looked for in
    /// (<see cref="WindowPathTerms.MaxShiftSeconds"/>) keeps two launches apart, so there is never a second
    /// ship. Pure apart from the turn source's answers.</para>
    /// </summary>
    internal sealed class WindowPathLaunches : SteppedLaunches
    {
        private readonly WindowPaths paths;

        // Set where the ship leaves at the hour its ground points it the right way: that hour is part of the offset.
        private readonly MoonLaunchTiming hours;

        internal WindowPathLaunches(WindowPaths paths, MoonLaunchTiming hours = null)
        {
            this.paths = paths;
            this.hours = hours;
        }

        // One launch: when it leaves, how much of that is early, how much later than the loop time's own arrival
        // the ship is at the target (negative: earlier), and what it waits there, going on round an orbit or
        // standing.
        private struct Run
        {
            internal double LaunchUT, EarlySeconds, LaterSeconds, WaitSeconds;
            internal bool WaitsInOrbit;
        }

        /// <summary>How far from the even step launch <paramref name="launch"/> leaves the planet.</summary>
        internal double OffsetSeconds(long launch)
            => hours != null ? hours.LaunchOffsetSeconds(launch) : paths.DepartureOffsetSeconds(launch);

        private double EvenUT(long launch)
            => unit.PhaseAnchorUT + launch * unit.CadenceSeconds + OffsetSeconds(launch);

        private double EarlySeconds(long launch)
        {
            if (!unit.LaunchHoldEngaged)
                return 0.0;
            double anchorUT = unit.PhaseAnchorUT + OffsetSeconds(launch);
            double early = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(
                anchorUT, unit.SpanStartUT, launch, unit.CadenceSeconds, unit.LaunchBodyRotationPeriodSeconds,
                unit.ArrivalTurnSource);
            if (!(early > 0.0))
                return 0.0;
            // The first copy never launches while the flight itself is still under way.
            return launch == 0 ? Math.Min(early, Math.Max(0.0, anchorUT - unit.SpanEndUT)) : early;
        }

        internal override double LaunchUT(long launch)
            => launch < 0 ? double.NaN : EvenUT(launch) - EarlySeconds(launch);

        internal override bool TryGetActive(double ut, out long launch)
        {
            launch = 0;
            if (double.IsNaN(ut) || double.IsInfinity(ut) || double.IsNaN(unit.PhaseAnchorUT) || !(unit.CadenceSeconds > 0.0))
                return false;
            double day = unit.LaunchHoldEngaged ? Math.Abs(unit.LaunchBodyRotationPeriodSeconds) : 0.0;
            double mostEarlier = day + (hours?.MostEarlierSeconds ?? paths.Terms.MaxShiftSeconds);
            // A launch is less than one step from its even one, on either side.
            for (long k = (long)Math.Floor((ut - unit.PhaseAnchorUT) / unit.CadenceSeconds) + 1; k >= 0; k--)
            {
                // Working out a window that cannot have left yet can take a third of a second (GroundLaunch).
                if (ut < unit.PhaseAnchorUT + k * unit.CadenceSeconds - mostEarlier)
                    continue;
                double evenUT = EvenUT(k);
                // The turn of a window is worked out only where it decides.
                if (ut < evenUT && !(day > 0.0 && ut >= evenUT - day && ut >= evenUT - EarlySeconds(k)))
                    continue;
                launch = k;
                return true;
            }
            return false;
        }

        internal override double NextLaunchUT(double nowUT)
        {
            if (double.IsNaN(unit.PhaseAnchorUT) || double.IsInfinity(unit.PhaseAnchorUT) || double.IsNaN(nowUT))
                return double.NaN;
            if (!(unit.CadenceSeconds > 0.0))
                return LaunchUT(0);
            long k = Math.Max(0L, (long)Math.Floor((nowUT - unit.PhaseAnchorUT) / unit.CadenceSeconds) - 1);
            while (EvenUT(k) < nowUT - 1e-6)
                k++;
            double next = LaunchUT(k);
            return next < nowUT - 1e-6 ? LaunchUT(k + 1) : next;
        }

        internal override double EndUT(long launch)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT;
            if (!(span > 0.0) || launch < 0)
                return double.NaN;
            return LiveUTAtTarget(launch, span) + (unit.ArrivalTurnSource?.SecondWait?.AllSeconds(launch) ?? 0.0);
        }

        /// <summary>When launch <paramref name="launch"/> has played <paramref name="playedSeconds"/> of its span (cuts
        /// taken out), the way there and the wait at the target behind it.</summary>
        internal double LiveUTAtTarget(long launch, double playedSeconds)
        {
            Run run = RunOf(launch, out double playedSpan);
            return run.LaunchUT + run.EarlySeconds + Math.Min(playedSeconds, playedSpan) + run.LaterSeconds + run.WaitSeconds;
        }

        private Run RunOf(long launch, out double playedSpan)
        {
            double arrivesLater = OffsetSeconds(launch) + paths.FlightTimeChangeSeconds(launch);
            // What is lined up at the target has moved on by as much as this window arrives off its even step.
            GhostPlaybackLogic.ResolveSpanLoopHoldsAndSlack(
                unit.SpanEndUT - unit.SpanStartUT, unit.CadenceSeconds, launch, unit.PhaseAnchorUT + arrivesLater,
                unit.SpanStartUT, unit.LoiterCuts,
                LandingTurnHold.HoldArrivingLater(unit.ArrivalHoldSeconds, arrivesLater, unit.ArrivalAlignPeriodSeconds),
                unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds, unit.ArrivalJointSecondaryPeriodSeconds,
                unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods, out playedSpan,
                out double wait, unit.ArrivalTurnSource);
            bool fliesOn = wait > 0.0 && unit.ArrivalTurnSource != null
                && unit.ArrivalTurnSource.ArrivesLaterSeconds(launch) > 0.0, inOrbit = fliesOn && !double.IsNaN(unit.OrbitWaitUT);
            double flownOn = fliesOn && !inOrbit ? wait : 0.0;
            double early = EarlySeconds(launch);
            return new Run
            {
                LaunchUT = EvenUT(launch) - early,
                EarlySeconds = early,
                LaterSeconds = paths.FlightTimeChangeSeconds(launch) + flownOn,
                WaitSeconds = wait - flownOn,
                WaitsInOrbit = inOrbit,
            };
        }

        /// <summary>How much later than the loop time's own arrival launch <paramref name="launch"/> reaches the
        /// target; negative when it is there earlier.</summary>
        internal double ArrivesLaterSeconds(long launch) => launch < 0 ? 0.0 : RunOf(launch, out _).LaterSeconds;

        /// <summary>How long the ship of launch <paramref name="launch"/> goes on round its orbit at the target
        /// until it leaves it (<see cref="GhostPlaybackLogic.LoopUnit.OrbitWaitUT"/>); 0 where it does not.</summary>
        internal double OrbitWaitSeconds(long launch)
        {
            if (launch < 0)
                return 0.0;
            Run run = RunOf(launch, out _);
            return run.WaitsInOrbit ? run.WaitSeconds : 0.0;
        }

        /// <summary>How much longer than recorded launch <paramref name="launch"/> takes to what it does at the
        /// target at <paramref name="recordedUT"/>: the longer (or shorter) flight, and the wait there once it is
        /// behind the ship.</summary>
        internal double AtTargetLaterSeconds(long launch, double recordedUT)
        {
            Run run = RunOf(launch, out _);
            return run.LaterSeconds + (recordedUT >= unit.ArrivalHoldAtUT || !run.WaitsInOrbit ? run.WaitSeconds : 0.0);
        }

        /// <summary>The loop frame at <paramref name="ut"/>.</summary>
        internal GhostPlaybackLogic.SpanLoopFrame FrameAt(double ut)
        {
            double start = unit.SpanStartUT;
            if (!(unit.SpanEndUT > start) || !TryGetActive(ut, out long launch))
                return new GhostPlaybackLogic.SpanLoopFrame(false, start, 0, false, false, start, 0);

            Run run = RunOf(launch, out double playedSpan);
            double phase = ut - run.LaunchUT;
            if (phase >= run.EarlySeconds + playedSpan + run.LaterSeconds + run.WaitSeconds)
                return new GhostPlaybackLogic.SpanLoopFrame(true, unit.SpanEndUT, launch, true, false, start, 0);

            phase = GhostPlaybackLogic.ApplyArrivalHoldToPhase(
                phase, GhostPlaybackLogic.LaunchHoldPhasePos(unit.RecordedSoiExitUT, unit.LoiterCuts, start), run.EarlySeconds);
            double arrivalUT = unit.AimedArrivalUT;
            double arrival = GhostPlaybackLogic.CompressSpanUT(arrivalUT, unit.LoiterCuts) - start;
            double stand = arrival - GhostPlaybackLogic.AimedArrivalStandSeconds;
            if (run.LaterSeconds > 0.0 && phase > stand && phase <= arrival + run.LaterSeconds)
                return new GhostPlaybackLogic.SpanLoopFrame(
                    true, arrivalUT - GhostPlaybackLogic.AimedArrivalStandSeconds, launch, false, false, start, 0, phase - stand);
            bool arrived = phase >= arrival + run.LaterSeconds;
            if (arrived)
                phase = Math.Max(arrival, phase - run.LaterSeconds);
            double holdAt = GhostPlaybackLogic.CompressSpanUT(unit.ArrivalHoldAtUT, unit.LoiterCuts) - start;
            double inOrbitUT = start, further = 0.0;
            if (run.WaitsInOrbit && GhostPlaybackLogic.TryFlyThroughArrivalHold(
                phase, holdAt, run.WaitSeconds, unit.ArrivalHoldAtUT, unit.ArrivalTurnSource, launch, ref inOrbitUT, ref further))
                return new GhostPlaybackLogic.SpanLoopFrame(true, inOrbitUT, launch, false, false, start, 0, further);
            phase = GhostPlaybackLogic.ApplyArrivalHoldToPhase(phase, holdAt, run.WaitSeconds);
            double loopUT = GhostPlaybackLogic.RecordedUTPastArrivalHold(
                phase, holdAt, run.WaitSeconds, unit.ArrivalHoldAtUT, start, unit.LoiterCuts);
            // Legs are half-open: a hair short of the arrival would read as the leg the ship has left.
            if (arrived && loopUT < arrivalUT)
                loopUT = arrivalUT;
            return new GhostPlaybackLogic.SpanLoopFrame(true, loopUT, launch, false, false, start, 0);
        }
    }
}
