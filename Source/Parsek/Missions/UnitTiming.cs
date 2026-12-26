using System;

namespace Parsek
{
    /// <summary>Which rules time one build of a loop unit
    /// (<c>MissionLoopUnitBuilder.HandOver</c>). The default is today's, from the switch-on.</summary>
    internal readonly struct UnitTiming
    {
        private readonly bool earlierReserve;
        private readonly double notBeforeUT;

        private UnitTiming(bool earlierRules, bool earlierReserve, double notBeforeUT,
            GhostPlaybackLogic.EarlierLoopRun earlierRun, bool isTrial, double windowBeforeSeconds = 0.0)
        {
            WindowBeforeSeconds = windowBeforeSeconds;
            EarlierRules = earlierRules;
            this.earlierReserve = earlierReserve;
            this.notBeforeUT = notBeforeUT;
            EarlierRun = earlierRun;
            IsTrial = isTrial;
        }

        /// <summary>The clock released with 1.0.5, frozen: whole-day launch windows, no room kept for a
        /// landing's wait, no turned departure or arrival, no moon launch, no kept first leg, no path
        /// turned to a moon, no wait before a landing.
        /// <paramref name="reserve"/> keeps the room, as unreleased builds did for routes.</summary>
        internal static UnitTiming Earlier(bool reserve = false)
            => new UnitTiming(true, reserve, 0.0, null, false);

        /// <summary>Today's rules with no launch before <paramref name="notBeforeUT"/>.</summary>
        internal static UnitTiming From(double notBeforeUT, GhostPlaybackLogic.EarlierLoopRun earlierRun = null)
            => new UnitTiming(false, false, notBeforeUT, earlierRun, false);

        /// <summary>The same timing for a unit worked out only to be read: it announces nothing.</summary>
        internal UnitTiming AsTrial()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, true, WindowBeforeSeconds);

        /// <summary>The same timing counted from the transfer window before its first, one period of
        /// <paramref name="synodicSeconds"/> earlier: its even step is over, its own path not yet
        /// (<see cref="Reaim.WindowPaths.WindowBeforeIsOpen"/>).</summary>
        internal UnitTiming FromTheWindowBefore(double synodicSeconds)
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, synodicSeconds);

        /// <summary>How much before the first possible launch the even steps are counted from.</summary>
        internal double WindowBeforeSeconds { get; }

        internal bool EarlierRules { get; }

        internal bool IsTrial { get; }

        /// <summary>The run the built unit finishes first.</summary>
        internal GhostPlaybackLogic.EarlierLoopRun EarlierRun { get; }

        internal bool ReservesLandingRoom => !EarlierRules || earlierReserve;

        /// <summary>The launches start over at a hand-over, counted from their first.</summary>
        internal bool StartsOver => !EarlierRules && notBeforeUT > 0.0;

        internal double FloorLaunches(double ut) => Math.Max(ut, notBeforeUT);
    }
}
