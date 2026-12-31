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
            GhostPlaybackLogic.EarlierLoopRun earlierRun, bool isTrial, double windowBeforeSeconds = 0.0,
            double startUT = 0.0, double lapsLeftOutSeconds = 0.0, bool isOf106 = false, bool stockLimits = false, bool finishesOneShip = false,
            bool docksBackAreOneStop = false, double roomToWaitDocked = 0.0, bool meetsRecordedStations = false)
        {
            IsOf106 = isOf106;
            StockLimits = stockLimits;
            FinishesOneShip = finishesOneShip;
            DocksBackAreOneStop = docksBackAreOneStop;
            RoomToWaitDocked = roomToWaitDocked;
            MeetsRecordedStations = meetsRecordedStations;
            WindowBeforeSeconds = windowBeforeSeconds;
            StartUT = startUT;
            LapsLeftOutSeconds = lapsLeftOutSeconds;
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

        /// <summary>The same timing as 1.0.6 had it, frozen: the one switch of every rule that came with 1.0.7
        /// (<see cref="Mission.LoopRules107FromUT"/>). A loop that begins in orbit flies every lap again before it lands
        /// (<see cref="FliesEveryLap"/>). In a loop from station to station no docked time in orbit is left out, nor
        /// counted on where a turned path is weighed against waiting for the stations. An interval nobody set sends copies
        /// (<see cref="LaunchSettings.UntouchedFliesOneShip"/>), and the flight's own ships are read as stations
        /// (<see cref="LaunchSettings.LeavesOutOwnShips"/>).</summary>
        internal UnitTiming AsOf106()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, true, StockLimits, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing by the speed limits of the stock system (<see cref="Reaim.SpeedLimits"/>), for a loop whose
        /// copies fly one after the other on one clock: one that is up cannot keep its path while the next ones get another.</summary>
        internal UnitTiming WithStockLimits()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, true, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing for a loop that begins at <paramref name="startUT"/> of its recording, a whole
        /// number of laps, <paramref name="lapsSeconds"/> in all, into it.</summary>
        internal UnitTiming BeginningAt(double startUT, double lapsSeconds)
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, startUT, lapsSeconds, IsOf106, StockLimits, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing for a unit worked out only to be read: it announces nothing.</summary>
        internal UnitTiming AsTrial()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, true, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing counted from the transfer window before its first, one period of
        /// <paramref name="synodicSeconds"/> earlier: its even step is over, its own path not yet
        /// (<see cref="Reaim.WindowPaths.WindowBeforeIsOpen"/>).</summary>
        internal UnitTiming FromTheWindowBefore(double synodicSeconds)
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, synodicSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing for a tour that sends a ship in every window, and before
        /// <see cref="Mission.LoopRules107FromUT"/> sent one at a time: its launches finish that ship's run themselves.</summary>
        internal UnitTiming FinishingOneShip()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, true, DocksBackAreOneStop, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing for a flight whose docks back at one station no launch can be timed to: they are one stop, as in
        /// 1.0.6 (<see cref="LaunchSettings.MeetsAStationAgain"/>), and its other places are met.</summary>
        internal UnitTiming WithDocksBackAsOneStop()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, FinishesOneShip, true, RoomToWaitDocked, MeetsRecordedStations);

        /// <summary>The same timing for a further ship of a flight whose ships have that much room to wait docked: how much that is
        /// takes a build of its own to find out, and the recorded flight has done it.</summary>
        internal UnitTiming WithRoomToWaitDocked(double seconds)
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, FinishesOneShip, DocksBackAreOneStop, seconds, MeetsRecordedStations);

        /// <summary>The same timing for a loop that nothing times to a station that was pushed, though the station as recorded can be
        /// met: it flies to that one, whole (<c>MissionLoopUnitBuilder.IsATourByItsRecordedStations</c>).</summary>
        internal UnitTiming WithStationsAsRecorded()
            => new UnitTiming(EarlierRules, earlierReserve, notBeforeUT, EarlierRun, IsTrial, WindowBeforeSeconds, StartUT, LapsLeftOutSeconds, IsOf106, StockLimits, FinishesOneShip, DocksBackAreOneStop, RoomToWaitDocked, true);

        /// <summary><see cref="WithStationsAsRecorded"/>.</summary>
        internal bool MeetsRecordedStations { get; }

        /// <summary><see cref="WithRoomToWaitDocked"/>; 0 where the build has to find out.</summary>
        internal double RoomToWaitDocked { get; }

        /// <summary>How much before the first possible launch the even steps are counted from.</summary>
        internal double WindowBeforeSeconds { get; }

        internal bool EarlierRules { get; }

        /// <summary>No lap flown before a landing is left out, or no more of them
        /// (<c>MissionLoopUnitBuilder.FirstPassLanding</c>).</summary>
        internal bool FliesEveryLap => EarlierRules || IsOf106 || LapsLeftOutSeconds > 0.0;

        /// <summary>Where in the recording the loop begins; 0 = where the mission does.</summary>
        internal double StartUT { get; }

        internal double LapsLeftOutSeconds { get; }

        internal bool IsTrial { get; }

        /// <summary>The rules of 1.0.7 are off (<see cref="AsOf106"/>).</summary>
        internal bool IsOf106 { get; }

        /// <summary><see cref="WithStockLimits"/>.</summary>
        internal bool StockLimits { get; }

        /// <summary>See <see cref="FinishingOneShip"/>.</summary>
        internal bool FinishesOneShip { get; }

        /// <summary><see cref="WithDocksBackAsOneStop"/>.</summary>
        internal bool DocksBackAreOneStop { get; }

        /// <summary>The run the built unit finishes first.</summary>
        internal GhostPlaybackLogic.EarlierLoopRun EarlierRun { get; }

        internal bool ReservesLandingRoom => !EarlierRules || earlierReserve;

        /// <summary>The launches start over at a hand-over, counted from their first.</summary>
        internal bool StartsOver => !EarlierRules && notBeforeUT > 0.0;

        internal double FloorLaunches(double ut) => Math.Max(ut, notBeforeUT);
    }
}
