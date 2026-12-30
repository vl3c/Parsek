using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The launches a loop unit flies and what each of them changes in the recorded run. It starts as
    /// the flight as recorded (<see cref="AsRecorded"/>), the chosen method of
    /// <see cref="MissionLoopUnitBuilder.LaunchMethods"/> fills it in, and the unit is built from it. A
    /// value nothing set keeps its default (NaN, null, -1), which every reader of the unit takes for
    /// "not used".
    /// </summary>
    internal sealed class LaunchPlan
    {
        /// <summary>The <see cref="LaunchMethod"/> that timed it; null for the flight as recorded, and for launches timed without the
        /// table.</summary>
        public string Method;
        /// <summary>The first launch.</summary>
        public double PhaseAnchorUT;
        /// <summary>Launch to launch, never shorter than the span.</summary>
        public double CadenceSeconds;
        /// <summary>Launch to launch of copies that may overlap.</summary>
        public double OverlapCadenceSeconds;

        /// <summary>A method timed the launches round one planet; false for the flight as recorded and
        /// between planets.</summary>
        public bool PhaseLocked;
        /// <summary>What of each member the launches draw, where that is less than the mission shows of it; null
        /// otherwise.</summary>
        public Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> MemberWindows;
        /// <summary>The ships that part from this flight's and go their own way round the Sun, each on a unit of its own; null
        /// for none. The unit of the first ship then holds no recording of theirs and ends with its own last.</summary>
        public List<PartedShip> Parted;
        public double SpanEndUT = double.NaN;
        /// <summary>The launches round one planet, one by one; null for an even cadence.</summary>
        public MissionRelaunchSchedule RelaunchSchedule;
        public bool ScheduleRejectedForOverlap;
        /// <summary>The live reading of the dock the run flies on to from its destination.</summary>
        public StationLockResult LaterDockLock;
        /// <summary>The same of the dock round the one moon of another planet that a flight is timed to; null for none.</summary>
        public List<StationLockResult> DockAtTheMoon;
        /// <summary>The same of every dock in orbit of a flight past other planets, in order; null when it meets no station.</summary>
        public List<StationLockResult> TourDocks;
        /// <summary>Of those round the Sun when the ship is drawn beside each from (<see cref="Reaim.TourPlan.BesideFromUT"/>), NaN for
        /// the others.</summary>
        public List<double> TourDocksBesideFromUT;
        /// <summary>The same for every dock after that one the launches are timed to, in order
        /// (<see cref="StationLadderInput.FurtherLegs"/>); null for none.</summary>
        public IReadOnlyList<StationLockResult> FurtherDockLocks;

        /// <summary>The path aimed anew for every window between planets, and those windows.</summary>
        public ReaimMissionPlan? Reaim;
        public ReaimWindowPlanner.ReaimWindowSchedule? ReaimSchedule;
        /// <summary>The member that flies between the planets, -1 without one.</summary>
        public int TransferMemberIndex = -1;
        /// <summary>Set only when the descent waits for the landing place.</summary>
        public string TransferMemberRecordingId;

        /// <summary>A start on the ground of a planet launches on whole days of it although it could leave at
        /// the hour that suits it: that way it flies more of the windows.</summary>
        public bool KeepsWholeDays;

        /// <summary>The time left out of every run.</summary>
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> LoiterCuts;
        /// <summary>The recorded instant a re-timed loiter at the target lines the planet up
        /// with.</summary>
        public double RetimedForUT = double.NaN;

        /// <summary>The laps left out before the landing are those of a level orbit
        /// (<see cref="DestinationLoiterTrim.DestinationLoiterTrimResult.FromALevelOrbit"/>).</summary>
        public bool LandsWithinALap;

        public ArrivalHoldPlanner.ArrivalHoldResult ArrivalHold = ArrivalHoldPlanner.ArrivalHoldResult.None;
        public EarlyLaunch LaunchHold = EarlyLaunch.None;
        public DescentWait Descent = DescentWait.None;
        public ReserveClock Unreserved = ReserveClock.None;

        internal sealed class PartedShip
        {
            public int[] MemberIndices;
            public Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> MemberWindows;
            /// <summary>From where it parts to the end of its last recording.</summary>
            public double SpanStartUT, SpanEndUT;
            public MissionRelaunchSchedule RelaunchSchedule;
        }

        /// <summary>Each launch leaves early enough that the ground is where it was, and waits the
        /// difference out before the edge of the launch planet's space
        /// (docs/dev/design-reaim-launch-hold-seam.md).</summary>
        internal struct EarlyLaunch
        {
            public bool Engaged;
            public double RotationPeriodSeconds;
            public double SoiExitUT;

            internal static EarlyLaunch None => new EarlyLaunch
            {
                RotationPeriodSeconds = double.NaN, SoiExitUT = double.NaN,
            };
        }

        /// <summary>The members that land wait in the parking orbit until the landing place comes
        /// round (docs/dev/plans/reaim-descent-trigger.md).</summary>
        internal struct DescentWait
        {
            public int[] MemberIndices;
            public double RecordedDeorbitUT;
            public double EndUT;
            public double RotationPeriodSeconds;
            public double LoiterPeriodSeconds;
            public double CaptureShiftSeconds;
            /// <summary>The end of the shifted parking orbit: the same frame as the shifted segments,
            /// not the recorded one of <see cref="RecordedDeorbitUT"/>.</summary>
            public double ParkingConicEndUT;
            /// <summary>Where the map's first line after the parking orbit starts, in the recorded
            /// frame.</summary>
            public double FirstDeorbitLegStartUT;

            internal static DescentWait None => new DescentWait
            {
                RecordedDeorbitUT = double.NaN, EndUT = double.NaN, RotationPeriodSeconds = double.NaN,
                LoiterPeriodSeconds = double.NaN, CaptureShiftSeconds = double.NaN,
                ParkingConicEndUT = double.NaN, FirstDeorbitLegStartUT = double.NaN,
            };
        }

        /// <summary>The clock before the landing room reserve raised the cadence.</summary>
        internal struct ReserveClock
        {
            public double CadenceSeconds;
            public double PhaseAnchorUT;

            internal static ReserveClock None => new ReserveClock
            {
                CadenceSeconds = double.NaN, PhaseAnchorUT = double.NaN,
            };
        }

        /// <summary>The flight as recorded, again and again at the asked period.</summary>
        internal static LaunchPlan AsRecorded(
            double phaseAnchorUT, double cadenceSeconds, double overlapCadenceSeconds)
            => new LaunchPlan
            {
                PhaseAnchorUT = phaseAnchorUT,
                CadenceSeconds = cadenceSeconds,
                OverlapCadenceSeconds = overlapCadenceSeconds,
            };

        /// <summary>A copy a method may write to and give up. Methods replace the lists and schedules a
        /// plan holds and never edit them, so the copy shares them.</summary>
        internal LaunchPlan Copy() => (LaunchPlan)MemberwiseClone();
    }
}
