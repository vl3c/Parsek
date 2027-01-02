using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// The aim of a flight that docks with a tilted or stretched station round another planet and then comes down to that
    /// planet's own ground (docs/dev/route-and-loop-rules.md, section 9). No turn of the arrival has both in place, so it is
    /// turned to the station alone, about the station's own orbit, and the ship stays docked until the planet has turned the
    /// place its way down begins back under the station's orbit, with the station there (<see cref="LandingWait"/>). From
    /// there on everything is drawn over the ground it was recorded over: samples as they are, orbits turned about the pole
    /// by as much as the ground has.
    /// <para>To the re-aim code it is one more aim (<see cref="IMoonAim"/>) with no moon. Pure.</para>
    /// </summary>
    internal sealed class GroundWaitArrivalAim : IMoonAim, IDockedWait
    {
        /// <summary>How many turns of the planet the passes are looked through. Not a limit on the wait (owner ruling
        /// 2026-12-24 11:14): a steep station is back in place within some 30, a high one within some 150, and one that goes
        /// round in step with the ground never is. The pass nearest to that is taken then.</summary>
        internal const int TurnsLookedThrough = 200;

        private const int AnswersKept = 128, Tried = 48;

        private readonly DockedStay stay;
        private readonly OrbitSegment station;
        private readonly double lapSeconds;
        private readonly StationLap lap;
        private readonly BodyRotation planet;
        private readonly LandingWait passes;
        private readonly TurnedBodies bodies;
        private readonly double[] onlyTurns;

        // How long the clock waits at the planet's edge before, for (arrivalShift, turn).
        private readonly Func<double, double, double> waitAtTheEdge;

        private readonly Dictionary<KeyValuePair<double, double>, Answer> answers =
            new Dictionary<KeyValuePair<double, double>, Answer>(new WindowTurnComparer());

        private GroundWaitArrivalAim(
            DockedStay stay, in OrbitSegment station, double lapSeconds, StationLap lap, in BodyRotation planet, LandingWait passes,
            Func<double, double, double> waitAtTheEdge, bool asOf106)
        {
            this.stay = stay;
            this.station = station;
            this.lapSeconds = lapSeconds;
            this.lap = lap;
            this.planet = planet;
            this.passes = passes;
            this.waitAtTheEdge = waitAtTheEdge;
            bodies = new TurnedBodies(planet.BodyName, null) { Axis = lap.Axis };
            onlyTurns = lap.IsFollowed(asOf106) ? null : new[] { ReaimPlaybackResolver.NextToNoTurnDeg };
        }

        /// <summary>
        /// The wait at the end of <paramref name="stay"/>. <paramref name="station"/>: the station's orbit at the recorded times.
        /// <paramref name="roomSeconds"/>: the longest a launch may wait docked. Null with <paramref name="reason"/> when no
        /// launch would find its landing place in that time. Pure.
        /// </summary>
        internal static GroundWaitArrivalAim TryRead(
            DockedStay stay, OrbitSegment station, double lapSeconds, StationLap lap, in BodyRotation planet, double roomSeconds,
            Func<double, double, double> waitAtTheEdge, out string reason, bool asOf106 = false)
        {
            station.endUT = stay.LeaveUT;
            LandingWait passes = !planet.Rotates ? null
                : LandingWait.TryBuild(station, planet.GravParameter, planet.RotationPeriod, out reason, TurnsLookedThrough,
                    StationLeaveBlend.MaxGapAtLeaveMeters);
            reason = "the ground does not come round under the station";
            if (passes == null)
                return null;
            double day = Math.Abs(planet.RotationPeriod), longest = 0.0;
            passes = passes.NoLongerThan(roomSeconds);
            int found = 0;
            for (int i = 0; i < Tried; i++)
                if (passes.TryRead(day * i / Tried, lapSeconds * (i * 7 % Tried) / Tried, out double wait, out _))
                {
                    found++;
                    longest = Math.Max(longest, wait);
                }
            if (found == 0)
            {
                reason = "the next launch leaves too soon for the wait at the station";
                return null;
            }
            reason = null;
            // Those between the ones tried may have to let a few more passes go by; with some that find none, all are looked at.
            return new GroundWaitArrivalAim(stay, station, lapSeconds, lap, planet,
                found < Tried ? passes : passes.NoLongerThan(longest + day + lapSeconds), waitAtTheEdge, asOf106);
        }

        public double LeaveUT => stay.LeaveUT;
        public string ShipRecordingId => stay.RecordingId;
        public OrbitSegment? StayOrbit => stay.StayOrbit;
        // The pair waits on the station's own orbit.
        public double ReadShare => 1.0;
        public double LongestWaitSeconds => passes.LongestSeconds;
        public bool MissesThePlace(double arrivalShiftSeconds, double pathDeg) => false;

        public double WaitSeconds(double arrivalShiftSeconds, double pathDeg)
            => pathDeg == 0.0 ? 0.0 : For(arrivalShiftSeconds, pathDeg).WaitSeconds;

        /// <summary>No turn follows the station: every launch comes in as recorded and waits for it at the planet's edge.</summary>
        internal bool OnlyWaits => onlyTurns != null;

        /// <summary><see cref="ReaimMissionPlan.LandsFromUT"/>.</summary>
        internal double StandsFromUT => FarSideUT;

        private double StandUT => DockedStay.StandAt(LeaveUT);
        private double FarSideUT => LeaveUT - TrajectoryMath.EdgeHoleSeconds;

        // What one window does. Of the recorded flight, as every aimed coast is.
        private sealed class Answer
        {
            internal bool InPlace;
            internal double WaitSeconds, GapMeters;
            // How far the ground has turned when the ship leaves the station, from the recorded instant on.
            internal double GroundDeg;
            // The last second of the stay, where the clock stands: the station's own orbit from where it is then on.
            internal List<OrbitSegment> Beside;
            internal readonly Dictionary<string, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>> Aimed =
                new Dictionary<string, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>>(StringComparer.Ordinal);
        }

        private Answer For(double arrivalShiftSeconds, double pathDeg)
        {
            var key = new KeyValuePair<double, double>(arrivalShiftSeconds, pathDeg);
            if (answers.TryGetValue(key, out Answer known))
                return known;
            if (answers.Count >= AnswersKept)
                answers.Clear();
            // So much later than recorded the ship is at the station, which has gone on round by `ahead` seconds of its lap.
            double later = arrivalShiftSeconds + waitAtTheEdge(arrivalShiftSeconds, pathDeg);
            double ahead = lap.ClockDegrees(pathDeg) / 360.0 * lapSeconds;
            if (ahead < 0.0)
                ahead += lapSeconds;
            var found = new Answer { InPlace = passes.TryRead(later - ahead, ahead, out double around, out double gap), GapMeters = gap };
            found.WaitSeconds = double.IsNaN(around) ? 0.0 : around - ahead;
            found.GroundDeg = (later + found.WaitSeconds) / planet.RotationPeriod % 1.0 * 360.0;
            OrbitSegment beside = station;
            beside.epoch -= ahead;
            beside.startUT = StandUT;
            beside.endUT = LeaveUT;
            found.Beside = new List<OrbitSegment> { beside };
            return answers[key] = found;
        }

        public IEnumerable<double> TellsApart => new[]
        {
            LeaveUT, lapSeconds, StayOrbit.HasValue ? 1.0 : 0.0, onlyTurns == null ? 0.0 : 1.0, passes.LongestSeconds, planet.RotationPeriod,
            station.semiMajorAxis, station.eccentricity, station.inclination, station.longitudeOfAscendingNode,
            station.argumentOfPeriapsis, station.meanAnomalyAtEpoch, station.epoch,
        };

        public IMoonWindowAim InWindow(double arrivalShiftSeconds) => new Window(this, arrivalShiftSeconds);

        private sealed class Window : IMoonWindowAim
        {
            private readonly GroundWaitArrivalAim owner;
            private readonly double shift;

            internal Window(GroundWaitArrivalAim owner, double arrivalShiftSeconds)
            {
                this.owner = owner;
                shift = arrivalShiftSeconds;
            }

            // A station that no turn follows is met where the recording has it.
            public IReadOnlyList<double> OnlyTurns => owner.onlyTurns;

            public bool Meets(double pathDeg) => owner.onlyTurns == null || Math.Abs(pathDeg - owner.onlyTurns[0]) < 1e-9;

            public bool Reaches(double pathDeg) => Meets(pathDeg);

            public double SharpestEdgeStep(double pathDeg) => 0.0;

            public double OverTheLimit(double pathDeg) => Meets(pathDeg) ? 0.0 : double.PositiveInfinity;

            public double WayOnExtraDegrees(double pathDeg, out double fromUT)
            {
                fromUT = double.NaN;
                return 0.0;
            }

            public TurnedBodies BodiesAt(string planet, double pathDeg) => owner.bodies;

            public List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
                => owner.PutInto(turned, shift, pathDeg);

            public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
                => owner.TrajectoryOf(recorded, shift, pathDeg);

            public bool MissesTheStation(double pathDeg) => false;

            public string Describe(double pathDeg) => owner.Describe(shift, pathDeg);
        }

        // The orbits from the instant the ship leaves on, turned with the ground instead of with the arrival. A fall to the
        // ground is left alone: the playback turns that one with the ground itself.
        private OrbitArrivalTurn.TurnedPieceSurface OverTheGround(
            List<OrbitSegment> orbits, List<TrackSection> sections, List<TrajectoryPoint> points, Answer a, double pathDeg,
            bool isTurned, string groundTailBody)
        {
            // Turned already, that turn is taken back first; else it is still to come and undone beforehand.
            OrbitArrivalTurn.TurnedPieceSurface result = isTurned
                ? Turn(orbits, sections, bodies, -pathDeg) : Turn(orbits, sections, planet.BodyName, a.GroundDeg);
            result = isTurned
                ? Turn(result.Segments, result.Sections ?? sections, planet.BodyName, a.GroundDeg)
                : Turn(result.Segments, result.Sections ?? sections, bodies, -pathDeg);
            result.Sections = result.Sections ?? sections;
            result.Points = points;
            result.Axis = null;
            return result;

            OrbitArrivalTurn.TurnedPieceSurface Turn(List<OrbitSegment> o, List<TrackSection> s, TurnedBodies about, double degrees)
                => OrbitArrivalTurn.TurnPieceSurface(o, s, about, degrees, groundTailBody, fromUT: FarSideUT);
        }

        private List<OrbitSegment> PutInto(List<OrbitSegment> turned, double arrivalShiftSeconds, double pathDeg)
        {
            if (turned == null || pathDeg == 0.0)
                return turned;
            Answer a = For(arrivalShiftSeconds, pathDeg);
            if (IsBeside(turned))
                turned = AimedCoast.Replace(turned, a.Beside, double.NegativeInfinity, double.PositiveInfinity);
            return OverTheGround(turned, null, null, a, pathDeg, true, null).Segments;
        }

        // Whether the pair is on these orbits when the clock stands.
        private bool IsBeside(List<OrbitSegment> orbits)
            => orbits.Exists(o => !o.isPredicted && o.startUT < StandUT && o.endUT >= FarSideUT
                && string.Equals(o.bodyName, planet.BodyName, StringComparison.Ordinal));

        private IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double arrivalShiftSeconds, double pathDeg)
        {
            if (recorded?.RecordingId == null || pathDeg == 0.0)
                return recorded;
            Answer a = For(arrivalShiftSeconds, pathDeg);
            if (a.Aimed.TryGetValue(recorded.RecordingId, out KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory> known)
                && ReferenceEquals(known.Key, recorded))
                return known.Value;
            IReadOnlyList<OrbitSegment> own = recorded.OrbitSegments;
            List<TrackSection> sections = recorded.TrackSections;
            List<TrajectoryPoint> points = recorded.Points;
            if (StayOrbit.HasValue && recorded.RecordingId == ShipRecordingId)
                ClimbStayOrbit.Put(StayOrbit.Value, planet, recorded, ref own, ref sections, ref points);
            List<OrbitSegment> orbits = own as List<OrbitSegment> ?? new List<OrbitSegment>(own ?? new OrbitSegment[0]);
            if (IsBeside(orbits))
            {
                // The arrival's turn is still to come.
                List<OrbitSegment> beside = a.Beside.ConvertAll(o => ReaimSegmentAssembler.TurnLaunchConic(o, -pathDeg, lap.Axis));
                orbits = AimedCoast.Replace(orbits, beside, double.NegativeInfinity, double.PositiveInfinity);
                sections = AimedCoast.Replace(sections, beside, planet) ?? sections;
                points = AimedCoast.Replace(points, beside, planet) ?? points;
            }
            string fallsOn = OrbitArrivalTurn.GroundTailBody(recorded.TerminalStateValue, recorded.OrbitSegments);
            OrbitArrivalTurn.TurnedPieceSurface s = OverTheGround(orbits, sections, points, a, pathDeg, false, fallsOn);
            if (recorded.EndUT > LeaveUT && fallsOn == null
                && string.Equals(recorded.TerminalOrbitBody, planet.BodyName, StringComparison.Ordinal))
                s.TerminalTurn = (lap.Axis != null ? lap.Axis.Turn(-pathDeg, planet.BodyName) : AboutThePole(-pathDeg)).After(AboutThePole(a.GroundDeg));
            var aimed = new ReaimedPieceTrajectory(recorded, s, 0.0, default(TurnedBodies));
            a.Aimed[recorded.RecordingId] = new KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>(recorded, aimed);
            return aimed;
        }

        private static TrajectoryMath.AxisTurn AboutThePole(double degrees)
            => TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), degrees);

        private string Describe(double arrivalShiftSeconds, double pathDeg)
        {
            var ic = CultureInfo.InvariantCulture;
            Answer a = For(arrivalShiftSeconds, pathDeg);
            return "waits=" + a.WaitSeconds.ToString("F1", ic) + "s docked, left at " + LeaveUT.ToString("F1", ic)
                + " for the ground of " + planet.BodyName + " turned=" + a.GroundDeg.ToString("F3", ic)
                + " gap=" + a.GapMeters.ToString("F0", ic) + "m" + (a.InPlace ? "" : " (no pass is near enough)");
        }

        public override string ToString() => "the ground of " + planet.BodyName + " after a wait docked (" + passes + ")";
    }
}
