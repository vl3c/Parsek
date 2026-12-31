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
    /// <para>The same holds for every first stop near home that needs a time of its own. From the ground of a moon up to a
    /// station round it, and from such a station down to that ground, everything before the wait turns with the moon's
    /// ground; the ship then waits docked, or landed. From a station of a planet to one of its moon, or back, it turns with
    /// the moon's orbit (<see cref="Moon"/>), and leaves when both stations stand on the turned way.</para>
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
        private readonly Func<double, string> lineUp;
        private readonly MoonCarriedTurn carried;
        private readonly Func<double, AimedMoonExit> aimed;
        private readonly IReadOnlyList<double> aimedFrom;
        private readonly bool stationAsRecorded;
        private readonly Dictionary<double, double> launchShifts = new Dictionary<double, double>();
        private readonly Dictionary<double, OrbitSegment> goneStays = new Dictionary<double, OrbitSegment>();

        /// <summary>The body the ship waits at: its ground carries the way up, but for <see cref="Moon"/>.</summary>
        internal string Body { get; }
        /// <summary>Its day against the stars, negative where it turns backwards.</summary>
        internal double DaySeconds => BodyTurn.RotationPeriod;
        /// <summary>The moon whose space the way up leaves or comes to, which carries it along its orbit; null where the
        /// ground does.</summary>
        internal string Moon => carried?.Moon.BodyName;
        /// <summary>How the way up is turned with <see cref="Moon"/>; null without one.</summary>
        internal MoonCarriedTurn Carried => carried;
        /// <summary>Set where the way between the two stations is aimed instead: each side of it has a turn of its own then
        /// (<see cref="WayOf"/>).</summary>
        internal bool IsAimed => aimed != null;
        /// <summary>The same way up aimed, for one whose line-ups are too rare to wait for; null where it is aimed already or
        /// cannot be. Worked out when asked for.</summary>
        internal ClimbToStation AimedInstead => aimedInstead?.Invoke();
        private readonly Func<ClimbToStation> aimedInstead;
        /// <summary>The bodies whose orbits are turned before the wait.</summary>
        internal TurnedBodies TurnedBodies => carried != null ? new TurnedBodies(carried.Planet.BodyName, Moon) : new TurnedBodies(Body, null);
        /// <summary>The real station the flight begins at; null for one that begins on the ground.</summary>
        internal LaunchStation First { get; }
        /// <summary>The ship waits landed on <see cref="Body"/>, not docked: it goes on from the ground.</summary>
        internal bool WaitsOnTheGround { get; }
        internal double DockUT { get; }
        /// <summary>The undock, or the liftoff, that ends the wait.</summary>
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
        /// <summary>The same for one launch, before its turn: on a way up that goes with a moon the station is met some
        /// seconds off its turned place, so the docked ship stands on the orbit the station really flies then. A station that is
        /// gone is met at its turned place and left at that of the flight on from it, <paramref name="asTheShipGoesOn"/> (null
        /// where that is not known: where the station would be), and the difference is made up while docked.</summary>
        internal OrbitSegment? StayOrbitOf(double undockShiftSeconds, Func<OrbitSegment, OrbitSegment> asTheShipGoesOn = null)
        {
            if (carried == null || !(StayOrbit is OrbitSegment stay))
                return StayOrbit;
            if (goneStays.TryGetValue(undockShiftSeconds, out OrbitSegment known))
                return known;
            if (NeedsTheWayOn && asTheShipGoesOn != null)
            {
                stay = asTheShipGoesOn(stay);
                stay.epoch += undockShiftSeconds;
            }
            stay.epoch -= LaunchShiftSeconds(undockShiftSeconds);
            if (aimed == null)
                stay.longitudeOfAscendingNode -= TurnDegrees(undockShiftSeconds);
            else if (WayOf(undockShiftSeconds)?.WholeTurnOn(Body) is TrajectoryMath.AxisTurn there)
                stay = there.Inverse().Turn(stay);
            if (!NeedsTheWayOn)
                return stay;
            if (goneStays.Count >= MaxKnown)
                goneStays.Clear();
            return goneStays[undockShiftSeconds] = ClimbStayOrbit.Between(StayOrbit.Value, stay, DockUT,
                UndockUT + undockShiftSeconds - LaunchShiftSeconds(undockShiftSeconds), BodyTurn.GravParameter);
        }
        /// <summary>Whether <see cref="StayOrbitOf"/> asks how the flight goes on: the station is gone.</summary>
        internal bool NeedsTheWayOn => carried != null && StayOrbit != null && stationAsRecorded;
        /// <summary>The recordings of the docked pair that are drawn on <see cref="StayOrbit"/>; null without one.</summary>
        internal ICollection<string> StayRecordings { get; }
        /// <summary>How <see cref="Body"/> turns.</summary>
        internal TrajectoryMath.BoundaryFrame.BodyRotation BodyTurn { get; }
        /// <summary>What tells the station's passes apart from those of another one, for a cache key.</summary>
        internal double PassEverySeconds { get; }
        internal double PassLateSeconds { get; }

        /// <param name="lastPassBefore">The launch shift of the station's last pass a launch can be taken on, at or before
        /// the shift asked with.</param>
        /// <param name="carried">How a way up that goes with a moon is turned.</param>
        /// <param name="stationAsRecorded">The station it waits at is no longer where the flight left it.</param>
        /// <param name="lineUp">How well a launch lines up, for the log.</param>
        /// <param name="aimed">What one between two stations flies that is aimed (<c>AimedLeg.WayOf</c>).</param>
        /// <param name="aimedFrom">Everything that is worked out from.</param>
        internal ClimbToStation(in TrajectoryMath.BoundaryFrame.BodyRotation bodyTurn, double dockUT, double holdUT, double undockUT, double stayCutSeconds,
            double longestWaitSeconds, double passEverySeconds, double passLateSeconds, Func<double, double> lastPassBefore,
            OrbitSegment? stayOrbit = null, ICollection<string> stayRecordings = null, LaunchStation first = null,
            bool waitsOnTheGround = false, MoonCarriedTurn carried = null, bool stationAsRecorded = false, Func<double, string> lineUp = null,
            Func<double, AimedMoonExit> aimed = null, IReadOnlyList<double> aimedFrom = null, Func<ClimbToStation> aimedInstead = null)
        {
            this.aimed = aimed;
            this.aimedFrom = aimedFrom;
            this.aimedInstead = aimedInstead;
            Body = bodyTurn.BodyName;
            BodyTurn = bodyTurn;
            this.carried = carried;
            this.stationAsRecorded = stationAsRecorded;
            First = first;
            WaitsOnTheGround = waitsOnTheGround;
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
            this.lineUp = lineUp;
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

        /// <summary>What a launch flies of an <see cref="IsAimed"/> way, with its turns; null on every other.</summary>
        internal AimedMoonExit WayOf(double undockShiftSeconds) => aimed?.Invoke(LaunchShiftSeconds(undockShiftSeconds));

        /// <summary>Everything this first leg is worked out from, for the digest of a window.</summary>
        internal IEnumerable<double> DigestValues
        {
            get
            {
                foreach (double number in new[] { DaySeconds, DockUT, HoldUT, StayCutSeconds, PassEverySeconds, PassLateSeconds, First?.UndockUT ?? 0.0 })
                    yield return number;
                for (int i = 0; i < (aimedFrom?.Count ?? 0); i++)
                    yield return aimedFrom[i];
            }
        }

        /// <summary>How far the ground, or the moon, and with it everything drawn before the wait, has turned about the
        /// pole: degrees in (-180, 180]; 0 on an <see cref="IsAimed"/> way, whose turns are not about it.</summary>
        internal double TurnDegrees(double undockShiftSeconds)
        {
            if (aimed != null)
                return 0.0;
            double launchShift = LaunchShiftSeconds(undockShiftSeconds);
            return OrbitArrivalTurn.Wrap180(carried?.Degrees(launchShift) ?? launchShift / DaySeconds % 1.0 * 360.0);
        }

        /// <summary>Whether a recording that begins at <paramref name="startUT"/> is flown before the undock: the ship on its
        /// way up, what it dropped there, and the stay.</summary>
        internal bool IsFlownBefore(double startUT) => startUT < HoldUT;

        /// <summary>Whether a recording is drawn on <see cref="StayOrbit"/> at <paramref name="recordedUT"/> in place of
        /// its samples.</summary>
        internal bool PutsOnTheStayOrbit(IPlaybackTrajectory piece, double recordedUT)
            => StayOrbit is OrbitSegment stay && recordedUT >= stay.startUT && recordedUT < stay.endUT
                && IsFlownBefore(piece.StartUT) && StayRecordings?.Contains(piece.RecordingId) == true;

        /// <summary><see cref="Describe"/>, and how well the launch lines up that goes on so much later than recorded.</summary>
        internal string DescribeWithLineUp(double undockShiftSeconds)
            => Describe() + (lineUp == null ? string.Empty : " lineUp0=[" + lineUp(LaunchShiftSeconds(undockShiftSeconds)) + "]");

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return (First == null ? "climb from the ground of " + Body
                    : "first leg from " + First.Name + (WaitsOnTheGround ? " to the ground of " + Body : (aimed != null ? " aimed with " : " with ") + Moon)) + ": passes every " + PassEverySeconds.ToString("F1", ic)
                + (WaitsOnTheGround ? "s, waits landed up to " : "s, waits docked up to ") + LongestWaitSeconds.ToString("F1", ic) + "s, leaves out "
                + StayCutSeconds.ToString("F1", ic) + "s of the stay";
        }
    }
}
