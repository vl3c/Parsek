using System;

namespace Parsek
{
    // The launches of a flight from the ground to a station, the rest waited out in the low orbit the ship
    // flew first (owner ruling 2026-12-24, "Yes, at any point"; rules file, sections 2 and 6): up to the wait
    // the path turns with the ground, after it with what the ship flies to. So the arrival alone is timed, a
    // launch and a wait later than recorded together, and what the wait has to be follows from it.
    //
    // The steps of the grid are arrivals: a launch stands its own wait before its step. Two kinds:
    // MoonMeeting (a station round the planet's moon) and LowOrbitLaunch (one round the planet itself). Pure.
    internal abstract class LowOrbitMeeting : ITurnedLaunchGrid
    {
        /// <summary>One launch: when it leaves, how long it waits in the low orbit, and what is left.</summary>
        internal struct Launch
        {
            /// <summary>The launch's delay after the recorded one, and its delay past the wait.</summary>
            public double LeavesAfterSeconds;
            public double ArrivesAfterSeconds;
            /// <summary>Null when it leaves the low orbit as recorded.</summary>
            public LadderCircling Wait;
            /// <summary>What it waits again before it lands, 0 for a flight that does not.</summary>
            public double LandingSeconds;
            public double LeftoverSeconds;
        }

        /// <summary>How fast the planet's ground turns (radians per second).</summary>
        protected readonly double groundRate;

        protected LowOrbitMeeting(LowOrbitWait lowOrbit, double planetDaySeconds, LowOrbitCompanions companions)
        {
            LowOrbit = lowOrbit;
            groundRate = 2.0 * Math.PI / planetDaySeconds;
            Companions = companions ?? LowOrbitCompanions.None;
        }

        public double PeriodSeconds { get; protected set; }
        public double BiasSeconds { get; protected set; }
        public LoopPathTurn PathTurn { get; protected set; }

        /// <summary>Where the ship waits; null for a flight that touches nothing of the planet.</summary>
        internal LowOrbitWait LowOrbit { get; }

        /// <summary>What flies beside the ship while it waits.</summary>
        internal LowOrbitCompanions Companions { get; }

        /// <summary>How far an announced launch may move with a station's new reading.</summary>
        internal virtual double MoveSlackSeconds => StationLadder.CommitmentMoveSlackSeconds;

        /// <summary>The arrival of step <paramref name="step"/> and the time error left at the station; false when
        /// that one cannot be flown. Pure.</summary>
        protected abstract bool TryReadArrival(long step, out double arrivesAfterSeconds, out double leftoverSeconds);

        /// <summary>How far the path has to be turned about the planet's axis for such an arrival (radians).</summary>
        protected abstract double TurnForArrival(double arrivesAfterSeconds);

        /// <summary>How far round the ship leaves its low orbit on such a launch, seen from its recorded place
        /// there (radians). Pure.</summary>
        protected virtual double TurnInTheWait(double leavesAfterSeconds, double seconds)
            => TurnToWaitFor(leavesAfterSeconds + seconds) + groundRate * seconds;

        /// <summary>The time error at the station of a launch that is on its way, whatever the station reads now.
        /// Not a number when the two do not meet. Pure.</summary>
        internal virtual double LeftoverOf(double leavesAfterSeconds, double waitSeconds)
            => LeftoverOrNaN(leavesAfterSeconds + waitSeconds);

        /// <summary>The launch that arrives on <paramref name="step"/>; false when it cannot be flown or no wait in
        /// the low orbit fits. Pure.</summary>
        internal virtual bool TryReadLaunch(long step, out Launch launch)
        {
            launch = default;
            if (!TryReadArrival(step, out double arrives, out double leftover))
                return false;
            launch.ArrivesAfterSeconds = launch.LeavesAfterSeconds = arrives;
            launch.LeftoverSeconds = leftover;
            if (LowOrbit == null)
                return true;
            double seconds = LowOrbit.SecondsFor(TurnToWaitFor(arrives), groundRate);
            if (!(seconds > LoopTurnBack.MinSeconds))
                return true;
            launch.LeavesAfterSeconds = arrives - seconds;
            return TryWait(launch.LeavesAfterSeconds, seconds, out launch.Wait);
        }

        /// <summary>The step of a launch that left <paramref name="leavesAfterSeconds"/> after the recorded one and
        /// waited <paramref name="waitSeconds"/>: the nearest one. Pure.</summary>
        internal virtual long StepOf(double leavesAfterSeconds, double waitSeconds)
            => (long)Math.Round((leavesAfterSeconds + waitSeconds + BiasSeconds) / PeriodSeconds);

        /// <summary>The wait of <paramref name="seconds"/> a flight that left <paramref name="leavesAfterSeconds"/>
        /// after the recorded one flies in the low orbit. Pure.</summary>
        internal virtual bool TryWait(double leavesAfterSeconds, double seconds, out LadderCircling wait)
        {
            wait = null;
            return LowOrbit != null
                && LowOrbit.TryMake(seconds, TurnInTheWait(leavesAfterSeconds, seconds), out wait);
        }

        // How much further the path has to be turned for such an arrival than the ground has turned by then.
        private double TurnToWaitFor(double arrivesAfterSeconds)
            => (TurnForArrival(arrivesAfterSeconds) - groundRate * arrivesAfterSeconds) % (2.0 * Math.PI);

        public abstract bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters);

        public abstract double LeftoverOrNaN(double offsetSeconds);
    }
}
