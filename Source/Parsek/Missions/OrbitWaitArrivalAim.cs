using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// The aim at a moon of a flight that circled round the planet before it flew on to that moon: it waits for
    /// the moon in that orbit (<see cref="LowOrbitWait"/>, rules file section 6) instead of at the planet's edge. What it
    /// waits for may be a second station as well (<see cref="IWaitedFor"/>); the moon stands for either here.
    /// Every window then has two turns. Up to the end of the recorded coast on the orbit the flight is turned as
    /// its path round the Sun came in; there the clock waits while the ship goes on round, and from there on
    /// everything is turned by as much as the ship went round further. The wait is the shortest that ends with
    /// the moon in reach of the ships' last coast.
    /// <para>To the re-aim code it is one more aim (<see cref="IMoonAim"/>) whose clock and whose part after the
    /// orbit follow from the first turn and the window. The angles are degrees about the planet's axis from the
    /// recorded flight. Pure.</para>
    /// </summary>
    internal sealed class OrbitWaitArrivalAim : IMoonAim
    {
        private const double Degree = Math.PI / 180.0;
        private const int AnswersKept = 128;
        // How often the turn of the far side is asked again for the wait it gives; it moves by a small share of that.
        private const int Settlings = 40;

        private readonly IWaitedFor moon;
        private readonly LowOrbitWait orbit;
        private readonly BodyRotation planet;
        private readonly Dictionary<KeyValuePair<double, double>, Answer> answers =
            new Dictionary<KeyValuePair<double, double>, Answer>(new PairComparer());

        // How long the clock waits at the planet's edge before, for (arrivalShift, turn); null for no wait there.
        private readonly Func<double, double, double> waitAtTheEdge;

        // What has to be at the moon as well when the ships come there, on a clock of its own: a station. A default value is none.
        private readonly LandingTurnHold.PlaceAtMoon place;

        // The most laps of the moon a ship waits docked for that. Each pass of the moon's path is a new chance: the coast to
        // the moon can be aimed for a little earlier or later than the pass itself.
        internal const int MostLapsForAPlace = 20;

        private OrbitWaitArrivalAim(IWaitedFor moon, LowOrbitWait orbit, in BodyRotation planet, string shipRecordingId,
            OrbitSegment? stayOrbit = null, Func<double, double, double> waitAtTheEdge = null,
            LandingTurnHold.PlaceAtMoon place = default(LandingTurnHold.PlaceAtMoon))
        {
            this.place = place;
            ShipRecordingId = shipRecordingId;
            StayOrbit = stayOrbit;
            this.waitAtTheEdge = waitAtTheEdge;
            this.moon = moon;
            this.orbit = orbit;
            this.planet = planet;
            searchedSeconds = MeetsAPlace ? MostLapsForAPlace * moon.LapSeconds
                : IsDocked ? LongestDockedWait(moon, orbit) : moon.LapSeconds;
        }

        // The waits looked at.
        private readonly double searchedSeconds;

        // The wait for the moon alone, for a window that finds none for the place there too.
        private OrbitWaitArrivalAim alone;

        /// <summary>This aim, with <paramref name="moonAlone"/>, the same wait for the moon alone, in the windows that have no
        /// way to both. A slightly tilted station cannot be left about half a round from its recorded place, and the part at
        /// the moon is not turned for a station there, so now and then every pass is closed.</summary>
        internal OrbitWaitArrivalAim OrElse(OrbitWaitArrivalAim moonAlone)
        {
            alone = moonAlone;
            answers.Clear();
            return this;
        }

        // The most times the ship lets the moon's path go by before it leaves the station. More would hold a ship for weeks.
        private const int MostPassesLetGo = 40;

        // The ship comes by the moon's path so many times in a lap of the moon, each time turned on by the same share of a
        // turn. Where some turns have no circle (LowOrbitWait.RefusedRadians), it takes as many passes as cannot all fall
        // among those: the clock has no other wait to fall back on. -1 when that never comes, near a whole number of passes.
        private static int PassesLetGo(IWaitedFor moon, LowOrbitWait orbit)
        {
            double refusedDeg = Math.Min(360.0, 2.0 * orbit.RefusedRadians / Degree * moon.FastestShareOfItsRate);
            return LowOrbitWait.LapsForEveryPlace(360.0 / LapsGainedOn(moon, orbit.Rate), 360.0 - refusedDeg, MostPassesLetGo);
        }

        private static double LongestDockedWait(IWaitedFor moon, LowOrbitWait orbit)
            => moon.LapSeconds * Math.Max(1.0, (PassesLetGo(moon, orbit) + 1) * moon.FastestShareOfItsRate / LapsGainedOn(moon, orbit.Rate));

        /// <summary>
        /// <paramref name="moon"/> with the wait in the last round, level orbit <paramref name="ship"/> flew round
        /// <paramref name="planet"/> before <paramref name="crossingUT"/>, where it passed the moon's edge. Null with
        /// <paramref name="reason"/> when it flew none, or anything else of the flight is drawn round there when it
        /// leaves: a ship left in the orbit would have to go on with a wait of its own behind it. Pure.
        /// </summary>
        internal static OrbitWaitArrivalAim TryRead(IWaitedFor moon, IReadOnlyList<MoonTrip.Piece> pieces, uint ship,
            in BodyRotation planet, double crossingUT, out string reason)
        {
            LowOrbitWait orbit = LowOrbitWait.TryFind(pieces, ship, planet, crossingUT, out reason);
            if (orbit == null)
                return null;
            if (!GainsALapOn(moon, orbit.Rate))
            {
                reason = "the ship goes round too slowly there to come by the moon's path once in every lap of the moon";
                return null;
            }
            Recording there = OnlyOneThere(pieces, ship, false, orbit.LeaveUT, out reason);
            if (reason != null)
                return null;
            if (there == null || !GhostPlaybackLogic.MemberFliesOrbitAt(there, StandAt(orbit.LeaveUT))
                || !Circles(there.OrbitSegments, planet.BodyName, StandAt(orbit.LeaveUT), orbit.LeaveUT - TrajectoryMath.EdgeHoleSeconds))
            {
                reason = "the ship is not on that orbit just before it leaves it";
                return null;
            }
            reason = null;
            return new OrbitWaitArrivalAim(moon, orbit, planet, there.RecordingId);
        }

        /// <summary>
        /// The same for a flight that docks with a station round <paramref name="planet"/> and flies on to the moon from
        /// there (rules file section 9): the clock waits at the edge until the station is in place
        /// (<paramref name="waitAtTheEdge"/>), and a second time at the end of the stay, with the ship docked, until the
        /// moon is. A stay with no orbit of its own is flown on the station's, <paramref name="stationOrbit"/> at the
        /// recorded times. The ship goes round with the real station, a lap in <paramref name="lapSeconds"/>. Null with
        /// <paramref name="reason"/> for a station that is not round and level, or when another part of the flight is
        /// drawn round that planet then. Pure.
        /// </summary>
        internal static OrbitWaitArrivalAim TryReadDocked(IWaitedFor moon, IReadOnlyList<MoonTrip.Piece> pieces,
            double dockUT, double undockUT, in OrbitSegment stationOrbit, double lapSeconds, in BodyRotation planet,
            Func<double, double, double> waitAtTheEdge, out string reason,
            LandingTurnHold.PlaceAtMoon place = default(LandingTurnHold.PlaceAtMoon))
        {
            if (!LowOrbitWait.IsRound(stationOrbit) || !LowOrbitWait.IsLevel(stationOrbit))
            {
                reason = "the station's orbit is stretched or tilted";
                return null;
            }
            double leaveUT = double.NaN;
            uint ship = 0;
            OrbitSegment last = default;
            foreach (MoonTrip.Piece piece in pieces)
                foreach (OrbitSegment o in piece.Recording?.OrbitSegments ?? new List<OrbitSegment>())
                {
                    double endUT = Math.Min(Math.Min(o.endUT, piece.ToUT), undockUT);
                    if (piece.Recording.IsDebris || o.isPredicted || !string.Equals(o.bodyName, planet.BodyName, StringComparison.Ordinal)
                        || !(endUT - Math.Max(Math.Max(o.startUT, piece.FromUT), dockUT) > ShortestStaySeconds) || endUT <= leaveUT)
                        continue;
                    leaveUT = endUT;
                    ship = piece.Recording.VesselPersistentId;
                    last = o;
                }
            OrbitSegment? stay = null;
            if (double.IsNaN(leaveUT))
            {
                leaveUT = undockUT;
                last = stationOrbit;
                Recording pair = null;
                foreach (MoonTrip.Piece piece in pieces)
                    if (piece.Recording is Recording r && !r.IsDebris && Math.Max(piece.FromUT, r.StartUT) < StandAt(leaveUT)
                        && Math.Min(piece.ToUT, r.EndUT) > StandAt(leaveUT))
                        pair = pair ?? r;
                ship = pair?.VesselPersistentId ?? 0u;
                if (pair != null && undockUT - Math.Max(dockUT, pair.StartUT) > ShortestStaySeconds)
                {
                    last.startUT = Math.Max(dockUT, pair.StartUT);
                    last.endUT = undockUT;
                    stay = last;
                }
            }
            last.endUT = leaveUT;
            // What is round another planet or the Sun then stands with the clock, as it does through a wait at the edge.
            string round = planet.BodyName, to = moon.MoonName;
            Recording there = OnlyOneThere(
                pieces.Where(p => !(StructureLocationFormatter.BodyAtUT(p.Recording, StandAt(leaveUT)) is string at) || at == round || at == to).ToList(),
                ship, true, leaveUT, out reason);
            if (reason == null && (there == null || (stay == null && !GhostPlaybackLogic.MemberFliesOrbitAt(there, StandAt(leaveUT)))))
                reason = "the docked ship is not on an orbit before it leaves the station";
            LowOrbitWait orbit = reason != null ? null : LowOrbitWait.AtTheEndOf(last, ship, planet.GravParameter, lapSeconds);
            if (reason == null && orbit == null)
                reason = "the orbit of the station does not propagate";
            if (orbit != null && !GainsALapOn(moon, orbit.Rate))
                reason = moon.MoonName == null ? "the two stations go round nearly together"
                    : "the station goes round too slowly to come by the moon's path once in every lap of the moon";
            else if (orbit != null && PassesLetGo(moon, orbit) < 0)
                reason = moon.MoonName == null ? "the tilted station meets the other one at the same few places alone"
                    : "the tilted station comes by the moon's path at the same few places in every lap of the moon";
            return reason != null ? null : new OrbitWaitArrivalAim(moon, orbit, planet, there.RecordingId, stay, waitAtTheEdge, place);
        }

        // Longer than the clock stands before the end of the stay, with the station's last approach behind it.
        private const double ShortestStaySeconds = 5.0;

        private static double StandAt(double leaveUT) => leaveUT - GhostPlaybackLogic.AimedArrivalStandSeconds;

        // The recording of `ship` that is drawn from the instant the clock stands up to where the ship leaves, null for
        // none. A reason when something else is drawn then: it would have to go on with a wait of its own behind it.
        private static Recording OnlyOneThere(IReadOnlyList<MoonTrip.Piece> pieces, uint ship, bool undocks, double leaveUT, out string reason)
        {
            reason = null;
            double standUT = StandAt(leaveUT);
            Recording there = null;
            foreach (MoonTrip.Piece piece in pieces)
            {
                Recording rec = piece.Recording;
                if (rec == null || !(Math.Max(piece.FromUT, rec.StartUT) <= leaveUT)
                    || !(Math.Min(piece.ToUT, rec.EndUT) > standUT) || ReferenceEquals(rec, there))
                    continue;
                // The next recording of the ship itself starts where it leaves; of a docked pair, that of both.
                if ((undocks || rec.VesselPersistentId == ship) && Math.Max(piece.FromUT, rec.StartUT) > standUT)
                    continue;
                if (there != null || rec.VesselPersistentId != ship || !(Math.Max(piece.FromUT, rec.StartUT) < standUT))
                {
                    reason = "something else of the flight is in that orbit too";
                    return null;
                }
                there = rec;
            }
            return there;
        }

        // Seen from the moon the ship must go a whole lap round in each lap of the moon, or some launches find no
        // moment to leave at; and as fast as the moon is at its fastest, or the search for that moment does not settle.
        private static bool GainsALapOn(IWaitedFor moon, double shipRate)
            => LapsGainedOn(moon, shipRate) >= moon.LeastLapsGained;

        private static double LapsGainedOn(IWaitedFor moon, double shipRate)
            => Math.Abs(shipRate * moon.LapSeconds / (2.0 * Math.PI) - moon.Direction);

        /// <summary>The recording of the ship while it waits.</summary>
        internal string ShipRecordingId { get; }

        /// <summary>The ship waits docked at the station the arrival is timed to
        /// (<see cref="TryReadDocked"/>), not alone in an orbit.</summary>
        internal bool IsDocked => waitAtTheEdge != null;

        /// <summary>The orbit of a stay docked at a station that was recorded in samples alone; null for every other
        /// wait.</summary>
        internal OrbitSegment? StayOrbit { get; }

        /// <summary>How long the clock waits in the orbit in a window that comes in turned by
        /// <paramref name="pathDeg"/>; 0 for one that is not turned.</summary>
        internal double WaitSeconds(double arrivalShiftSeconds, double pathDeg)
            => pathDeg == 0.0 ? 0.0 : For(arrivalShiftSeconds, pathDeg).WaitSeconds;

        /// <summary>The window waits for the moon alone (<see cref="OrElse"/>), so the station there is not in its place.</summary>
        internal bool MissesThePlace(double arrivalShiftSeconds, double pathDeg)
            => MeetsAPlace && pathDeg != 0.0 && For(arrivalShiftSeconds, pathDeg) is Answer a && !(a.Found && ReferenceEquals(a.Moon, moon));

        /// <summary>The most any window waits (<see cref="For"/>).</summary>
        internal double LongestWaitSeconds => Math.Max(searchedSeconds, alone?.LongestWaitSeconds ?? 0.0);

        /// <summary>How fast the orbit is read while the clock waits (<see cref="LowOrbitWait.ReadShare"/>).</summary>
        internal double ReadShare => orbit.ReadShare;

        /// <summary>The recorded instant the ship leaves the orbit at, and the clock waits at.</summary>
        internal double LeaveUT => orbit.LeaveUT;

        // What one window does in the orbit. Of the recorded flight, as every aimed coast is.
        private sealed class Answer
        {
            internal bool Found, InReach;
            // What was waited for, whose aim the ships fly.
            internal IWaitedFor Moon;
            internal double WaitSeconds, FurtherDeg;
            // The shift of the arrival the moon is asked with.
            internal double MoonShiftSeconds;
            internal List<OrbitSegment> Circle;
            internal readonly Dictionary<string, Surface> Surfaces = new Dictionary<string, Surface>(StringComparer.Ordinal);
        }

        private sealed class Surface
        {
            internal IPlaybackTrajectory Recorded, Aimed;
        }

        // Looked up for every drawn ghost on every frame, so the pair hashes without a box.
        private sealed class PairComparer : IEqualityComparer<KeyValuePair<double, double>>
        {
            public bool Equals(KeyValuePair<double, double> a, KeyValuePair<double, double> b)
                => a.Key.Equals(b.Key) && a.Value.Equals(b.Value);

            public int GetHashCode(KeyValuePair<double, double> p)
                => unchecked(p.Key.GetHashCode() * 397 ^ p.Value.GetHashCode());
        }

        /// <summary>The shortest wait that has the moon in reach, for a window that comes in turned by
        /// <paramref name="pathDeg"/>; else the shortest that leads there with a burn no ship makes
        /// otherwise.</summary>
        private Answer For(double arrivalShiftSeconds, double pathDeg)
        {
            var key = new KeyValuePair<double, double>(arrivalShiftSeconds, pathDeg);
            if (answers.TryGetValue(key, out Answer known))
                return known;
            if (answers.Count >= AnswersKept)
                answers.Clear();
            double shift = arrivalShiftSeconds;
            var found = new Answer { MoonShiftSeconds = arrivalShiftSeconds, Moon = moon };
            // The moon goes on through the wait at the edge too.
            arrivalShiftSeconds += waitAtTheEdge?.Invoke(arrivalShiftSeconds, pathDeg) ?? 0.0;
            double lap = 2.0 * Math.PI / Math.Abs(orbit.Rate), gained = LapsGainedOn(moon, orbit.Rate);
            // One that goes round nearly as fast as the ship comes by once in many laps: a try in each finds one moment again.
            // Whole laps, after which the ship is back at its place.
            if (gained < 1.0)
                lap *= Math.Max(1.0, Math.Floor(0.5 * moon.LapSeconds / gained / lap));
            double over = double.PositiveInfinity;
            for (long laps = 0; laps * lap < searchedSeconds && !found.InReach; laps++)
            {
                if (!TryWaitAfter(laps * lap, arrivalShiftSeconds, pathDeg, out double seconds, out double furtherDeg)
                    || !(seconds < searchedSeconds))
                    continue;
                if (MeetsAPlace && !TryMoveOntoThePlace(arrivalShiftSeconds, ref seconds, ref furtherDeg))
                    continue;
                double farDeg = pathDeg + furtherDeg, moonShift = MeetsAPlace ? arrivalShiftSeconds + seconds : arrivalShiftSeconds;
                IMoonWindowAim atMoon = moon.InWindow(moonShift);
                bool inReach = atMoon.Meets(farDeg);
                // Where none is in reach the first one flies its burn all the same; with a place to meet too there are many to
                // choose from, and the least burn is taken, at worst with a sharper corner at the moon's edge than Reaches allows.
                double cost = inReach || !MeetsAPlace ? 0.0
                    : ((atMoon as MoonArrivalCoasts)?.OverTheLimit(farDeg) ?? double.PositiveInfinity) + (atMoon.Reaches(farDeg) ? 0.0 : CostPastTheCorner);
                if ((!inReach && !(MeetsAPlace ? cost < over : !found.Found && atMoon.Reaches(farDeg)))
                    || !orbit.TryMake(seconds, furtherDeg * Degree, out LadderCircling circling))
                    continue;
                OrbitSegment circle = circling.Orbit;
                circle.startUT = StandUT;
                circle.endUT = orbit.LeaveUT;
                found.Found = true;
                found.InReach = inReach;
                over = cost;
                found.WaitSeconds = seconds;
                if (MeetsAPlace)
                    found.MoonShiftSeconds = moonShift;
                found.FurtherDeg = furtherDeg;
                found.Circle = new List<OrbitSegment> { circle };
            }
            if (!found.Found && alone != null)
                found = alone.For(shift, pathDeg);
            return answers[key] = found;
        }

        // More than any burn or corner is over its limit by.
        private const double CostPastTheCorner = 1e6;

        private bool MeetsAPlace => place.PeriodSeconds > 0.0;

        // The ship leaves so much sooner or later than the moon's path asks for as has the place at the moon there with it; the
        // coast to the moon is aimed for that. It never leaves before the recorded stay is over.
        private bool TryMoveOntoThePlace(double arrivalShiftSeconds, ref double seconds, ref double furtherDeg)
        {
            seconds -= Math.IEEERemainder(arrivalShiftSeconds + seconds + place.AheadSeconds, place.PeriodSeconds);
            furtherDeg = Math.IEEERemainder(orbit.TurnAfter(seconds) / Degree, 360.0);
            return seconds > 0.0 && seconds < searchedSeconds;
        }

        // The wait within a lap of `earliest` whole laps after which the ship leaves where the path to the moon then
        // starts: that path is turned as far as the moon has it at that time.
        private bool TryWaitAfter(
            double earliest, double arrivalShiftSeconds, double pathDeg, out double seconds, out double furtherDeg)
        {
            double rate = 2.0 * Math.PI / moon.LapSeconds * moon.Direction, part = 0.0;
            if (LapsGainedOn(moon, orbit.Rate) < moon.LapsGainedToSettle)
                return TryWaitUntilItComesBy(earliest, orbit.Rate - rate, Further, out seconds, out furtherDeg);
            seconds = earliest;
            furtherDeg = Further(earliest);
            bool settled = false;
            for (int i = 0; i < Settlings && !settled; i++)
            {
                part = orbit.SecondsFor(furtherDeg * Degree - rate * part, rate);
                double next = Further(earliest + part);
                settled = Math.Abs(Math.IEEERemainder(next - furtherDeg, 360.0)) < 1e-10;
                furtherDeg = next;
            }
            // About no wait at all or a whole round of it, the uneven way round of a station can have the search go back and forth.
            if (!settled && moon.LapsGainedToSettle > 0.0)
                return TryWaitUntilItComesBy(earliest, orbit.Rate - rate, Further, out seconds, out furtherDeg);
            seconds = earliest + part;
            return !double.IsNaN(seconds) && !double.IsNaN(furtherDeg);

            double Further(double wait) => Math.IEEERemainder(
                moon.PathDegrees((arrivalShiftSeconds + wait) / moon.LapSeconds % 1.0 * 360.0) - pathDeg, 360.0);
        }

        // How closely the moment is looked at where the two swing past each other several times before one is gone by.
        private const int LooksPerLap = 24;

        // The same for one that goes round so nearly with the ship that it swings ahead and back by more in a lap than the ship
        // gains on it: the first moment after `earliest` at which the two are together, looked for from where the swing can
        // bring them there. `gainRate` is what the ship gains, in radians a second about the planet's axis.
        private bool TryWaitUntilItComesBy(
            double earliest, double gainRate, Func<double, double> furtherAt, out double seconds, out double furtherDeg)
        {
            double swing = 2.0 * moon.LapsGainedToSettle, step = Math.Min(moon.LapSeconds, 2.0 * Math.PI / Math.Abs(gainRate)) / LooksPerLap;
            double from = earliest, behind = Behind(from);
            if (behind < 0.0)
                behind += 2.0 * Math.PI;
            from += Math.Max(0.0, (behind - swing) / Math.Abs(gainRate));
            double last = from + 2.0 * swing / Math.Abs(gainRate) + moon.LapSeconds;
            seconds = furtherDeg = double.NaN;
            behind = Behind(from);
            for (double to = from + step; to < last + step; from = to, to += step)
            {
                double then = Behind(to);
                // Together, and not half a lap apart.
                if (behind >= 0.0 && then <= 0.0 && behind - then < Math.PI)
                {
                    for (int i = 0; i < Settlings; i++)
                    {
                        double half = 0.5 * (from + to);
                        if (Behind(half) > 0.0)
                            from = half;
                        else
                            to = half;
                    }
                    seconds = to;
                    furtherDeg = furtherAt(to);
                    return true;
                }
                behind = then;
            }
            return false;

            // How far the ship has yet to gain, in (-pi, pi].
            double Behind(double wait) => Math.IEEERemainder(
                (furtherAt(wait) * Degree - orbit.TurnAfter(wait)) * Math.Sign(gainRate), 2.0 * Math.PI);
        }

        // ------------------------------------------------------------------ what the re-aim code asks

        /// <summary>How far the clock lets the moon go on until the ships leave the orbit, in degrees of its
        /// lap; 0 for a window that is not turned, whose clock has the moon in its recorded place.</summary>
        internal double ClockDegrees(double arrivalShiftSeconds, double pathDeg)
        {
            if (pathDeg == 0.0)
                return 0.0;
            Answer a = For(arrivalShiftSeconds, pathDeg);
            return a.Found
                ? Math.IEEERemainder((arrivalShiftSeconds + a.WaitSeconds) / moon.LapSeconds, 1.0) * 360.0
                : moon.ClockDegrees(pathDeg);
        }

        internal double PathDegrees(double clockDeg) => moon.PathDegrees(clockDeg);

        public IMoonWindowAim InWindow(double arrivalShiftSeconds) => new Window(this, arrivalShiftSeconds);

        // One window; what it found out is kept by the owner (For).
        private sealed class Window : IMoonWindowAim
        {
            private readonly OrbitWaitArrivalAim owner;
            private readonly double shift;

            internal Window(OrbitWaitArrivalAim owner, double arrivalShiftSeconds)
            {
                this.owner = owner;
                shift = arrivalShiftSeconds;
            }

            public IReadOnlyList<double> OnlyTurns => null;

            // Whatever the window's own turn is, no other one does better: the wait is found from it.
            public bool Meets(double pathDeg) => owner.For(shift, pathDeg).InReach;

            public bool Reaches(double pathDeg) => owner.For(shift, pathDeg).Found;

            // A pass of a wait has its corner chosen with it.
            public double SharpestEdgeStep(double pathDeg) => Reaches(pathDeg) ? 0.0 : double.PositiveInfinity;

            public double WayOnExtraDegrees(double pathDeg, out double fromUT)
            {
                fromUT = owner.FarSideUT;
                return pathDeg == 0.0 ? 0.0 : owner.For(shift, pathDeg).FurtherDeg;
            }

            public TurnedBodies BodiesAt(string planet, double pathDeg)
            {
                double further = WayOnExtraDegrees(pathDeg, out _);
                IWaitedFor waitedFor = pathDeg == 0.0 ? owner.moon : owner.For(shift, pathDeg).Moon;
                return new TurnedBodies(planet, owner.moon.MoonName,
                    Math.IEEERemainder(further + waitedFor.MoonExtraDegrees(pathDeg + further), 360.0));
            }

            public List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
                => owner.PutInto(turned, recordingId, shift, pathDeg);

            public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
                => owner.TrajectoryOf(recorded, shift, pathDeg);

            public bool MissesTheStation(double pathDeg) => owner.MissesThePlace(shift, pathDeg);

            public string Describe(double pathDeg) => owner.Describe(shift, pathDeg);
        }

        private IMoonWindowAim AtTheMoon(Answer answer, double arrivalShiftSeconds)
            => (answer?.Moon ?? moon).InWindow(answer?.MoonShiftSeconds ?? arrivalShiftSeconds);

        private List<OrbitSegment> PutInto(
            List<OrbitSegment> turned, string recordingId, double arrivalShiftSeconds, double pathDeg)
        {
            Answer a = turned == null || pathDeg == 0.0 ? null : For(arrivalShiftSeconds, pathDeg);
            if (a == null || !a.Found)
                return AtTheMoon(a, arrivalShiftSeconds).PutInto(turned, recordingId, pathDeg);
            if (Circles(turned))
                turned = AimedCoast.Replace(turned,
                    a.Circle.ConvertAll(c => ReaimSegmentAssembler.RotateLanForParkRephase(c, pathDeg)),
                    double.NegativeInfinity, double.PositiveInfinity);
            return AtTheMoon(a, arrivalShiftSeconds).PutInto(
                OrbitArrivalTurn.TurnPieceSurface(
                    turned, null, null, planet.BodyName, a.FurtherDeg, 0.0, fromUT: FarSideUT).Segments,
                recordingId, pathDeg + a.FurtherDeg);
        }

        // Whether the ship is on these orbits when the clock stands: a later one starts with the wait behind it.
        private bool Circles(List<OrbitSegment> orbits) => Circles(orbits, planet.BodyName, StandUT, FarSideUT);

        private static bool Circles(List<OrbitSegment> orbits, string planet, double standUT, double farSideUT)
            => orbits != null && orbits.Exists(o => !o.isPredicted && o.startUT < standUT && o.endUT >= farSideUT
                && string.Equals(o.bodyName, planet, StringComparison.Ordinal));

        private double StandUT => LeaveUT - GhostPlaybackLogic.AimedArrivalStandSeconds;
        private double FarSideUT => LeaveUT - TrajectoryMath.EdgeHoleSeconds;

        private IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double arrivalShiftSeconds, double pathDeg)
        {
            Answer a = recorded?.RecordingId == null || pathDeg == 0.0 ? null : For(arrivalShiftSeconds, pathDeg);
            if (a == null || !a.Found)
                return AtTheMoon(a, arrivalShiftSeconds).TrajectoryOf(recorded, pathDeg);
            if (!a.Surfaces.TryGetValue(recorded.RecordingId, out Surface surface))
                a.Surfaces[recorded.RecordingId] = surface = new Surface();
            if (!ReferenceEquals(surface.Recorded, recorded))
            {
                IPlaybackTrajectory far = AtTheMoon(a, arrivalShiftSeconds).TrajectoryOf(recorded, pathDeg + a.FurtherDeg);
                IReadOnlyList<OrbitSegment> own = far.OrbitSegments;
                List<TrackSection> sections = far.TrackSections;
                List<TrajectoryPoint> points = far.Points;
                if (StayOrbit.HasValue && recorded.RecordingId == ShipRecordingId)
                    ClimbStayOrbit.Put(StayOrbit.Value, planet, recorded, ref own, ref sections, ref points);
                List<OrbitSegment> orbits = own as List<OrbitSegment> ?? new List<OrbitSegment>(own ?? new OrbitSegment[0]);
                if (Circles(orbits))
                {
                    orbits = AimedCoast.Replace(orbits, a.Circle, double.NegativeInfinity, double.PositiveInfinity);
                    sections = AimedCoast.Replace(sections, a.Circle, planet) ?? sections;
                    points = AimedCoast.Replace(points, a.Circle, planet) ?? points;
                }
                OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                    orbits, sections, points, planet.BodyName, a.FurtherDeg, 0.0, fromUT: FarSideUT);
                s.Sections = s.Sections ?? sections;
                s.Points = s.Points ?? points;
                surface.Recorded = recorded;
                surface.Aimed = new ReaimedPieceTrajectory(recorded, s, 0.0, default(TurnedBodies));
            }
            return surface.Aimed;
        }

        public IEnumerable<double> TellsApart => moon.TellsApart.Concat(new[] { LeaveUT, orbit.Rate, waitAtTheEdge == null ? 0.0 : 1.0, StayOrbit.HasValue ? 1.0 : 0.0,
            place.PeriodSeconds, place.AheadSeconds });

        private string Describe(double arrivalShiftSeconds, double pathDeg)
        {
            var ic = CultureInfo.InvariantCulture;
            Answer a = For(arrivalShiftSeconds, pathDeg);
            return !a.Found ? "no wait in the orbit leads to the moon, " + AtTheMoon(a, arrivalShiftSeconds).Describe(pathDeg)
                : "waits=" + a.WaitSeconds.ToString("F1", ic) + "s in the orbit left at " + LeaveUT.ToString("F1", ic)
                    + " further=" + a.FurtherDeg.ToString("F3", ic) + (ReferenceEquals(a.Moon, moon) ? " " : " for the moon alone ")
                    + AtTheMoon(a, arrivalShiftSeconds).Describe(pathDeg + a.FurtherDeg);
        }

        public override string ToString() => moon + " after a wait in the orbit (" + orbit + ")";
    }
}
