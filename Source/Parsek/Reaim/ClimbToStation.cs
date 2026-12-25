using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// The way up from the ground of the launch planet to the station a flight to another planet leaves
    /// (<see cref="LaunchStation"/>, docs/dev/route-and-loop-rules.md section 9). The undock is timed by the window. The
    /// launch goes at the last pass of the station over the turned launch site before that, so the climb rides the ground
    /// and meets the station, and the ship waits docked for what is left: less than one pass
    /// (<see cref="WaitSeconds"/>). The rest of the recorded stay is left out (<see cref="StayCutSeconds"/>).
    /// <para>A launch is told by its undock shift: how long after the recorded undock the ship leaves the station.
    /// Everything recorded before the undock is flown at the launch shift, everything after it at the undock shift.
    /// Plain numbers; the station's passes are a delegate.</para>
    /// </summary>
    internal sealed class ClimbToStation
    {
        /// <summary>Why a flight is not timed this way when the wait has no room before the next launch.</summary>
        internal const string TooRare = "the station passes too rarely over the launch site to wait docked for each window";

        private const int MaxKnown = 256;

        private readonly Func<double, double> lastPassBefore;
        private readonly Dictionary<double, double> launchShifts = new Dictionary<double, double>();

        internal string Planet { get; }
        /// <summary>The planet's day against the stars, negative where it turns backwards.</summary>
        internal double DaySeconds => PlanetTurn.RotationPeriod;
        internal double DockUT { get; }
        internal double UndockUT { get; }
        /// <summary>The recorded instant the clock waits at, docked and before the undock: on an orbit where there is one,
        /// because a ship that waits there goes on round the planet, and a sample stands still over the ground.</summary>
        internal double HoldUT { get; }
        /// <summary>The docked time before <see cref="HoldUT"/> the flight leaves out.</summary>
        internal double StayCutSeconds { get; }
        /// <summary>The longest a launch can wait docked: the longest gap between two passes.</summary>
        internal double LongestWaitSeconds { get; }
        /// <summary>The orbit the docked ship is on through a stay recorded in samples alone
        /// (<see cref="ClimbStayOrbit"/>); null for one recorded on an orbit.</summary>
        internal OrbitSegment? StayOrbit { get; }
        /// <summary>The recordings of the docked pair that are drawn on <see cref="StayOrbit"/>; null without one.</summary>
        internal ICollection<string> StayRecordings { get; }
        /// <summary>How the planet turns.</summary>
        internal TrajectoryMath.BoundaryFrame.BodyRotation PlanetTurn { get; }
        /// <summary>What tells the station's passes apart from those of another one, for a cache key.</summary>
        internal double PassEverySeconds { get; }
        internal double PassLateSeconds { get; }

        /// <param name="lastPassBefore">The launch shift of the station's last pass a launch can be taken on, at or before
        /// the shift asked with.</param>
        internal ClimbToStation(string planet, in TrajectoryMath.BoundaryFrame.BodyRotation planetTurn, double dockUT, double holdUT, double undockUT, double stayCutSeconds,
            double longestWaitSeconds, double passEverySeconds, double passLateSeconds, Func<double, double> lastPassBefore,
            OrbitSegment? stayOrbit = null, ICollection<string> stayRecordings = null)
        {
            Planet = planet;
            PlanetTurn = planetTurn;
            StayOrbit = stayOrbit;
            StayRecordings = stayRecordings;
            DockUT = dockUT;
            HoldUT = holdUT;
            UndockUT = undockUT;
            StayCutSeconds = stayCutSeconds;
            LongestWaitSeconds = longestWaitSeconds;
            PassEverySeconds = passEverySeconds;
            PassLateSeconds = passLateSeconds;
            this.lastPassBefore = lastPassBefore;
        }

        /// <summary>How long after the recorded launch the ship lifts off.</summary>
        internal double LaunchShiftSeconds(double undockShiftSeconds)
        {
            if (launchShifts.TryGetValue(undockShiftSeconds, out double known))
                return known;
            if (launchShifts.Count >= MaxKnown)
                launchShifts.Clear();
            return launchShifts[undockShiftSeconds] = lastPassBefore(undockShiftSeconds + StayCutSeconds);
        }

        /// <summary>How long the ship waits docked, on top of the stay it is drawn with.</summary>
        internal double WaitSeconds(double undockShiftSeconds)
            => undockShiftSeconds + StayCutSeconds - LaunchShiftSeconds(undockShiftSeconds);

        /// <summary>How far the ground, and with it everything drawn before the undock, has turned about the planet's
        /// pole: degrees in (-180, 180].</summary>
        internal double TurnDegrees(double undockShiftSeconds)
            => OrbitArrivalTurn.Wrap180(LaunchShiftSeconds(undockShiftSeconds) / DaySeconds % 1.0 * 360.0);

        /// <summary>Whether a recording that begins at <paramref name="startUT"/> is flown before the undock: the ship on its
        /// way up, what it dropped there, and the stay.</summary>
        internal bool IsFlownBefore(double startUT) => startUT < HoldUT;

        /// <summary>Whether a recording is drawn on <see cref="StayOrbit"/> at <paramref name="recordedUT"/> in place of
        /// its samples.</summary>
        internal bool PutsOnTheStayOrbit(IPlaybackTrajectory piece, double recordedUT)
            => StayOrbit is OrbitSegment stay && recordedUT >= stay.startUT && recordedUT < stay.endUT
                && IsFlownBefore(piece.StartUT) && StayRecordings?.Contains(piece.RecordingId) == true;

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "climb from the ground of " + Planet + ": passes every " + PassEverySeconds.ToString("F1", ic)
                + "s, waits docked up to " + LongestWaitSeconds.ToString("F1", ic) + "s, leaves out "
                + StayCutSeconds.ToString("F1", ic) + "s of the stay";
        }
    }
}
