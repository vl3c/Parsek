using System;
using System.Collections.Generic;

namespace Parsek
{
    // The launches of a flight timed by what it meets alone, a station or a moon, whatever its other end stands
    // on (owner ruling 2026-12-24, "Yes, at any point"; rules file, sections 2, 3 and 6). What the launch does on
    // its way to bring the ends together follows from it: it goes round the low orbit it flew for a part of a lap
    // more, takes a coast a little longer or shorter, or stands on the ground.
    //
    // They stand on no even grid. Six kinds: MoonMeeting (a flight between a planet and its moon), MoonRoundTrip
    // (from a moon to a station of its planet and back), LowOrbitLaunch (from the ground to a station round the same
    // planet), GroundWaitLaunch (the wait on the ground between two such stations), SameStationLaunch (down to the
    // ground, and back to one or not) and TurnedStationsLaunch (from station to station, in space or by the ground). Pure.
    internal abstract class LowOrbitMeeting : ITurnedLaunchGrid
    {
        /// <summary>One launch: when it leaves, what it changes on its way, and what is left. Immutable.</summary>
        internal class Launch
        {
            /// <summary>The launch's delay after the recorded one, and its delay at what it is timed by.</summary>
            public readonly double LeavesAfterSeconds;
            public readonly double ArrivesAfterSeconds;
            /// <summary>The first wait on its way, null when it flies that part as recorded.</summary>
            public readonly LadderCircling Wait;
            /// <summary>How late it is at the station it docks with, else at the moon.</summary>
            public readonly double LeftoverSeconds;
            /// <summary>The same at its later dock number <paramref name="laterDock"/>, from 1 on: at the station it
            /// flies on to where it meets two, and at those after it.</summary>
            internal virtual double LeftoverAtLaterDock(int laterDock) => LeftoverSeconds;
            /// <summary>Whether it meets that station when it is so late there: within <paramref name="toleranceSeconds"/>, the first
            /// station's, or what the launch was chosen by.</summary>
            internal virtual bool MeetsLaterDock(int laterDock, double leftoverSeconds, double toleranceSeconds)
                => Math.Abs(leftoverSeconds) <= toleranceSeconds;
            /// <summary>What it adds and leaves out, in the order it is flown.</summary>
            public readonly PathChange[] Changes;
            /// <summary>How that turns the parts of its path.</summary>
            internal readonly LoopPathLaunch Path;

            internal Launch(
                double leavesAfterSeconds, double arrivesAfterSeconds, LadderCircling wait, double leftoverSeconds,
                PathChange[] changes, LoopPathLaunch path)
            {
                LeavesAfterSeconds = leavesAfterSeconds;
                ArrivesAfterSeconds = arrivesAfterSeconds;
                Wait = wait;
                LeftoverSeconds = leftoverSeconds;
                Changes = changes;
                Path = path;
            }

            /// <summary>The seconds it runs longer than recorded.</summary>
            internal double ExtraSeconds
            {
                get
                {
                    double extra = 0.0;
                    foreach (PathChange c in Changes)
                        extra += c.Seconds;
                    return extra;
                }
            }

            /// <summary>The wait before a landing after its station; 0 for none.</summary>
            internal virtual double LandingSeconds => 0.0;

            /// <summary>What its ships are aimed at a moon by; null for a flight to none.</summary>
            internal virtual MoonLaunch? OfTheMoon => null;

            /// <summary>True when a stage it drops comes down beside its place, or hangs on its way.</summary>
            internal virtual bool LeavesStagesOut => Wait != null;

            /// <summary>True when it stays docked for less than recorded, all in all, so its run is over sooner.</summary>
            internal virtual bool LeavesDockedTimeOut => false;

            /// <summary>The wait that stands at the recorded instant <paramref name="ut"/>, null for none.</summary>
            internal virtual LadderCircling WaitAt(double ut) => Wait != null && Wait.AtUT == ut ? Wait : null;

            /// <summary>What it changes besides <see cref="Wait"/>, as it is saved; null for nothing.</summary>
            internal virtual LadderWait[] ToWaits() => null;

            /// <summary>For the log: what of it no other field says.</summary>
            internal virtual string Words() => "";
        }

        protected LowOrbitMeeting(LowOrbitWait lowOrbit, LowOrbitCompanions companions)
        {
            LowOrbit = lowOrbit;
            Companions = companions ?? LowOrbitCompanions.None;
        }

        public double PeriodSeconds { get; protected set; }
        public double BiasSeconds { get; protected set; }
        public LoopPathTurn PathTurn { get; protected set; }

        /// <summary>Where the ship waits first; null for a flight that waits in no low orbit on its way out.</summary>
        internal LowOrbitWait LowOrbit { get; }

        /// <summary>What flies beside the ship while it waits.</summary>
        internal LowOrbitCompanions Companions { get; }

        /// <summary>The moon the path is turned to; null for a flight to none.</summary>
        internal virtual MoonTurn Moon => null;

        /// <summary>The waits in a low orbit its launches fly, null where a way has none.</summary>
        internal virtual IEnumerable<LowOrbitWait> LowOrbitWaits => new[] { LowOrbit };

        /// <summary>What a landing after the station does with the ground; null for a flight that has none to wait
        /// for.</summary>
        internal virtual LandingAfterLaps Landing => null;

        /// <summary>The station the flight starts at, as the launches were timed to it; null with none.</summary>
        internal PhaseConstraint? StartStation { get; set; }

        /// <summary>The path turns with <see cref="StartStation"/>, so the ship is drawn beside it as it stands and never where
        /// the recording had it (<see cref="StartStationPhase"/>).</summary>
        internal bool StartStationAsItStands { get; set; }

        /// <summary>The same for a ship that docks at this recorded time or later: from the flight's return to that station on its path
        /// turns with it, and how early or late it was at the first undock says nothing any more. Not a number for a flight that does
        /// not come back to it.</summary>
        internal double StartStationAsItStandsFromUT { get; set; } = double.NaN;

        /// <summary>What the flight is, for the log.</summary>
        internal virtual string Name => "longer low orbit";

        /// <summary>True when nothing after a docked stay on the ground is timed, so a schedule may leave a part of that
        /// stay out (<see cref="MissionRelaunchSchedule.StayCuts"/>).</summary>
        internal virtual bool LetsDockedTimeOut => false;

        /// <summary>The least time from <paramref name="launch"/> to the next one, which never starts over its run of
        /// <paramref name="spanSeconds"/> as recorded; <paramref name="leastSeconds"/> is that of a launch that changes
        /// nothing. Pure.</summary>
        internal virtual double SpacingAfter(Launch launch, double leastSeconds, double spanSeconds)
            => Math.Max(leastSeconds, spanSeconds + Math.Max(0.0, launch.ExtraSeconds));

        /// <summary>How far an announced launch may move with a station's new reading.</summary>
        internal virtual double MoveSlackSeconds => StationLadder.CommitmentMoveSlackSeconds;

        /// <summary>The launch of step <paramref name="step"/>; false when it cannot be flown. Pure.</summary>
        internal abstract bool TryReadLaunch(long step, out Launch launch);

        /// <summary>
        /// A launch as it was saved: it left <paramref name="leavesAfterSeconds"/> after the recorded one, waited
        /// <paramref name="circling"/> and changed <paramref name="later"/> besides. Null with
        /// <paramref name="problem"/> when this recording has no place for one of them any more. Pure.
        /// </summary>
        internal abstract Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem);

        /// <summary>The step of a launch that left and arrived so long after the recorded one: the nearest one.
        /// Pure.</summary>
        internal virtual long StepOf(double leavesAfterSeconds, double arrivesAfterSeconds)
            => (long)Math.Round((arrivesAfterSeconds + BiasSeconds) / PeriodSeconds);

        /// <summary>How far the path of such a launch is turned at its station, as the seconds the body the
        /// station goes round takes to turn that far; not a number where that is not known. Pure.</summary>
        internal virtual double TurnedSecondsAtStation(Launch launch) => double.NaN;

        /// <summary>The recorded instant of the last wait in a low orbit before <paramref name="ut"/>; negative
        /// infinity for none. Pure.</summary>
        internal virtual double LastWaitBefore(double ut)
            => LowOrbit != null && LowOrbit.LeaveUT < ut ? LowOrbit.LeaveUT : double.NegativeInfinity;

        /// <summary>True when what the launch waits between the two recorded instants, both at its station, it waits in that
        /// station's own orbit: it is as late there at the second one as at the first. Pure.</summary>
        internal virtual bool WaitsBesideItsStation(double fromUT, double toUT) => false;

        public abstract bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters);

        public abstract double LeftoverOrNaN(double offsetSeconds);

        /// <summary>Whether no launch is taken that is not on time at dock number <paramref name="laterDock"/>. A dock the
        /// flight is not timed by is no such one. Pure.</summary>
        internal virtual bool MeetsAlways(int laterDock) => false;
    }
}
