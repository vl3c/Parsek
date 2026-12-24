using System.Collections.Generic;

namespace Parsek
{
    // The inputs and the result of the one up-front wait search
    // (docs/dev/plans/plan-one-wait-schedule.md sections 3 and 4): a run is an ordered list of
    // places where it can wait and an ordered list of meetings it has to be on time for.
    // Every number is relative to the recorded flight: no change at any place is the recording.
    // The station ladder builds one for a run that can wait after its first dock
    // (StationLadder.ToWaitPlan).

    /// <summary>Where a run can wait. The order of the members is the tie-break of the search
    /// (plan section 4 step 5): between two choices that reach the same pass of the object met,
    /// the one that changes fewer steps of the earlier kind wins.</summary>
    internal enum WaitKind : byte
    {
        /// <summary>The launch, on a grid of whole steps (a station's lap, a pad day, a transfer
        /// window). Place 0 only.</summary>
        StartGrid = 0,
        /// <summary>The launch, at any instant. Place 0 only.</summary>
        FreeStart = 1,
        CoastLaps = 2,
        ParkingLaps = 3,
        DockedLaps = 4,
        /// <summary>A stop on the ground, any number of seconds.</summary>
        GroundPause = 5,
        /// <summary>The hold at the edge of a sphere of influence, any number of seconds.</summary>
        SoiHold = 6,
        /// <summary>Whole laps of an orbit between two stations' (<see cref="LadderCircling"/>): saved
        /// among a run's waits, never a place of a wait search.</summary>
        CirclingLaps = 7,
        /// <summary>Any number of seconds in the low orbit a launch from the ground began with
        /// (<see cref="LowOrbitLaunch"/>): saved as one step of that length, never a place of a wait
        /// search.</summary>
        LowOrbit = 8,
    }

    /// <summary>What a meeting is with: the thing whose period the error is wrapped into.</summary>
    internal enum WaitObject : byte
    {
        Station = 0,
        BodyRotation = 1,
        MoonConfiguration = 2,
    }

    /// <summary>What a meeting is for. Only <see cref="Return"/> changes the search: it is let go
    /// on the destination's grid.</summary>
    internal enum WaitRole : byte
    {
        Destination = 0,
        /// <summary>Back at the station the run started from.</summary>
        Return = 1,
        Next = 2,
        Landing = 3,
        LaunchDay = 4,
    }

    /// <summary>Which launch wins when several meet everything.</summary>
    internal enum WaitOrder : byte
    {
        /// <summary>The station ladder's rule: the launch that docks soonest.</summary>
        DocksSoonest = 0,
        /// <summary>The first launch that fits, then the fewest changed laps (the pad's rule).</summary>
        FirstLaunchFewestLaps = 1,
    }

    /// <summary>One place a run can wait at.</summary>
    internal struct WaitPlace
    {
        public WaitKind Kind;
        /// <summary>The recorded stretch the wait is put into or cut from; <see cref="EndUT"/> not
        /// a number for a wait at an instant. A meeting lies outside it. Not read for place 0.</summary>
        public double AtUT, EndUT;
        /// <summary>The seconds of one step (a lap, a day); not read for a place that waits any
        /// number of seconds.</summary>
        public double StepSeconds;
        /// <summary>A <see cref="WaitKind.StartGrid"/>'s live phase bias: launch k is at
        /// <c>UT0 - BiasSeconds + k * StepSeconds</c>.</summary>
        public double BiasSeconds;
        /// <summary>The whole steps in the recording: no run leaves out more.</summary>
        public long RecordedSteps;
        /// <summary>The steps a run may change, against the recording. The start grid has none.</summary>
        public long MinSteps, MaxSteps;
        /// <summary>The seconds a <see cref="WaitKind.GroundPause"/> or <see cref="WaitKind.SoiHold"/>
        /// may change, against the recording (a stop recorded for 57 s and held to 10 s is -47).
        /// It takes the least when nothing needs more.</summary>
        public double MinSeconds, MaxSeconds;
        /// <summary>Where the clock wraps to repeat a lap; not a number when it holds and the ship
        /// coasts on. For the clock, not read by the search.</summary>
        public double WrapStartUT;
    }

    /// <summary>One meeting a run has to be on time for.</summary>
    internal struct WaitMeeting
    {
        public WaitObject Kind;
        public WaitRole Role;
        public uint Pid;
        /// <summary>The recorded instant of the meeting.</summary>
        public double UT;
        public double PeriodSeconds;
        /// <summary>The live object at <c>u</c> stands where the recording had it at
        /// <c>u + BiasSeconds</c>.</summary>
        public double BiasSeconds;
        public double ToleranceSeconds;
        /// <summary>The same for a negative error (<see cref="StationLadderStrict.LateLimitSeconds"/>).</summary>
        public double LateLimitSeconds;
        /// <summary>A launch that misses it is not taken; false = its error is reported only.</summary>
        public bool Strict;
        /// <summary>The index of the last place that moves it.</summary>
        public int AfterPlace;

        /// <summary>True for an error the meeting takes, widened by <paramref name="slackSeconds"/>. Pure.</summary>
        internal bool Takes(double errorSeconds, double slackSeconds)
            => errorSeconds <= ToleranceSeconds + slackSeconds && -errorSeconds <= LateLimitSeconds + slackSeconds;
    }

    /// <summary>One launch's search.</summary>
    internal sealed class WaitPlanInput
    {
        public double UT0;
        /// <summary>In recorded order; place 0 is the launch.</summary>
        public IReadOnlyList<WaitPlace> Places;
        public IReadOnlyList<WaitMeeting> Meetings;
        /// <summary>How far past the due time a launch is looked for.</summary>
        public double CapSeconds;
        public WaitOrder Order;
        /// <summary>True for a station ladder: with no launch in the cap that meets everything, the
        /// run flies on the grid of the first station it docks at (rung 4).</summary>
        public bool FallsBackToDestinationGrid;
        public string Tag;
    }

    /// <summary>The waits of one launch, index-aligned with the input's places and meetings.</summary>
    internal struct WaitChoice
    {
        /// <summary>Changed steps per place; the grid step for the launch.</summary>
        public long[] Steps;
        /// <summary>Changed seconds per place that waits any number of them; the launch's seconds
        /// after UT0 for a <see cref="WaitKind.FreeStart"/>.</summary>
        public double[] Seconds;
        /// <summary>The signed error per meeting, positive = the ship is late.</summary>
        public double[] Errors;
        /// <summary>How much longer than recorded the run is (negative = shorter).</summary>
        public double AddedSeconds;
        /// <summary>True when the launch is on the destination's grid (rung 4).</summary>
        public bool OnDestinationGrid;
        /// <summary>True when every strict meeting is met; false on a rung 4 run that comes back
        /// to a start station out of place.</summary>
        public bool Within;
        /// <summary>Why nothing was found; null when a launch was.</summary>
        public string Why;
        /// <summary>Why a place is not used and keeps its recorded wait, null for a used one.</summary>
        public string[] Dropped;
        public int Tries;
    }
}
