using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// Everything the choice of a mission's launches reads. The loop-unit build makes it once, and
    /// every method of <see cref="MissionLoopUnitBuilder.LaunchMethods"/> gets it by <c>in</c>, so none
    /// can change it for the next one. Whatever is added here has to be in
    /// <see cref="MissionLoopUnitBuilder.BuildSignature"/>, or a cached unit keeps an old launch.
    /// </summary>
    internal struct LaunchPlanRequest
    {
        public Mission Mission;
        public LaunchSettings Settings;
        public RecordingTree Tree;
        public MissionStructure Structure;
        /// <summary>The trip whose stations time the launches; null when none does
        /// (<see cref="TripTiming.Deciding"/>).</summary>
        public MissionTrip Trip;
        /// <summary>The trip as read from the flight, also when it times nothing (<see cref="Trip"/> is then
        /// null).</summary>
        public MissionTrip ReadTrip;
        /// <summary>Why a loop between two stations is not timed by them, as a
        /// <see cref="LaunchRefusals"/> word; null for every other flight.</summary>
        public string TripRefusal;

        public IReadOnlyList<Recording> Committed;
        /// <summary>The unit's members as committed-list indices, by start; the first is the
        /// owner.</summary>
        public List<int> MemberIndices;
        public Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> MemberWindowByIndex;
        /// <summary>Members with a predicted fall past the span's end.</summary>
        public int FallMembers;

        public double SpanStartUT;
        public double SpanEndUT;
        /// <summary>The docked time left out of the run, and how many of the cuts lie before the
        /// flight.</summary>
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> DockedCuts;
        public int LeadCuts;

        /// <summary>A landing from a level orbit was worked out to come down within one lap, and its way in turns
        /// (<see cref="LaunchSettings.LandsWithinALap"/>).</summary>
        public bool LandsWithinALap;

        /// <summary>The asked launch-to-launch period, never shorter than the span.</summary>
        public double CadenceSeconds;
        /// <summary>The same period as asked, for copies that overlap.</summary>
        public double OverlapCadenceSeconds;
        /// <summary>No launch before this: the later of the switch-on and the end of the flight
        /// itself.</summary>
        public double ReferenceUT;
        /// <summary>The same, also where <see cref="ReferenceUT"/> stands a transfer window earlier because a
        /// window that began before it is still open (<see cref="UnitTiming.WindowBeforeSeconds"/>).</summary>
        public double LaunchNotBeforeUT;
        /// <summary>What its launches are counted by already (<see cref="Mission.KeptWindows"/>).</summary>
        public KeptWindows Kept;

        public IBodyInfo Bodies;
        /// <summary>A timing that is only compared with another one: what it reads is not remembered and holds no
        /// route.</summary>
        public bool OnlyCompares;
        /// <summary>The speeds a launch may differ by, for this home planet; those of the stock system where the launches are
        /// still timed without them (<see cref="LaunchSettings.LimitsOfHome"/>).</summary>
        public SpeedLimits Limits => Settings.LimitsOfHome ? LimitsOf(Bodies) : default;

        /// <summary>The same for a game with these bodies.</summary>
        internal static SpeedLimits LimitsOf(IBodyInfo bodies)
        {
            string home = (bodies as ITourBodies)?.HomeName;
            return home == null ? default : SpeedLimits.OfHome(bodies.GravParameter(home), bodies.Radius(home));
        }

        public TransitedBodyRotationMode RotationMode;
        public bool ForceFaithful;

        /// <summary>What has to be back in place, with the station lock applied.</summary>
        public ConstraintExtraction Extraction;
        /// <summary>The live reading of the first station a flight to another planet docks with there
        /// (the between-planets method times the arrival to it); a default value for none.</summary>
        public StationLockResult TargetStation;
        /// <summary>The moon of that planet the flight goes on to after its stay there; null for none.
        /// <see cref="Extraction"/> no longer names it: the launches wait for it docked.</summary>
        public string MoonPastTheStation;
        /// <summary>The flight comes down to that planet's ground after its stay there, and no turn has the two in place: the
        /// launches wait docked until the landing place has come round.</summary>
        public bool GroundPastTheStation;
        /// <summary>The stations it docks with round moons of that planet, when there are any; else null.</summary>
        public MissionLoopUnitBuilder.StationsAtMoons StationsAtMoons;
        /// <summary>The live reading of the station the flight docks with round that moon, when every launch is to meet both;
        /// a default value otherwise.</summary>
        public StationLockResult StationAtTheMoon;
        /// <summary>The moon of that planet the flight passes before it docks there, and does not come back to; null for
        /// none. The launches wait for the moon, on a turn that has the station in place too.</summary>
        public string MoonBeforeTheStation;
        /// <summary>The same before the station lock, which the departure turn reads.</summary>
        public ConstraintExtraction DepartureExtraction;
        /// <summary>The one period that fits <see cref="Extraction"/>, or none.</summary>
        public PeriodicitySolution Periods;

        /// <summary>The live reading of the station the flight docks with.</summary>
        public StationLockResult StationLock;
        /// <summary>The live reading of the station the flight starts at;
        /// <see cref="OriginRead"/> is false when it starts at none.</summary>
        public StationLockResult OriginLock;
        public bool OriginRead;

        public double Span => SpanEndUT - SpanStartUT;
        /// <summary>The trip names a station to be timed to.</summary>
        public bool HasDestinationStation => Trip != null && Trip.DestinationFocus.IsSet;
        public bool LeavesDockedTimeOut => DockedCuts != null && DockedCuts.Count > 0;
    }
}
