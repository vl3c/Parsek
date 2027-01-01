using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Reaim
{
    // A flight that stays near one planet and waits there for long (route-and-loop-rules.md, "long-wait").
    internal sealed partial class TourPlan
    {
        internal const string ReasonNoLongStop = "no-long-wait";
        internal const string ReasonNoStop = "no-stop-to-wait-at";
        internal const string ReasonTooMuchInPlace = "more-in-place-than-a-turn-and-a-time-can-do";
        internal const string ReasonTiltsTheLaps = "a-tilted-station-tilts-the-laps";

        /// <summary>What is flown after the long wait of a flight that never leaves its planet: turned and timed for itself, as the way
        /// up to the wait (<see cref="WayThere"/>) is. The plan then has this one piece and no arc. Null on every other flight.</summary>
        internal TourSide WayOn { get; private set; }

        /// <summary>The live time at which a launch leaves the stop that <see cref="WayThere"/> leads to.</summary>
        internal double LeavesTheStopUT(TourAim aim)
            => WayOn != null ? WayOn.StopUT(aim) : aim.AnchorUT[0] + Pieces[0].PlayedSinceAnchor(WayThere.Stay.AtUT);

        /// <summary>
        /// Reads a flight that never leaves the planet it starts at, and stands on the ground, is docked or goes round one round, level orbit
        /// for longer than a launch needs: the longest such wait that both sides of it can do without. The inputs are those of <see cref="Read"/>. Null with
        /// the reason when it has none. With <paramref name="atEachStop"/> instead one that has more in place than one turn and one time can do: it waits at each
        /// stop until the next is in place. Pure.
        /// </summary>
        internal static TourPlan ReadAtHome(
            IReadOnlyList<OrbitSegment> recorded, IReadOnlyList<KeyValuePair<string, double>> groundTouches, ITourBodies bodies, double spanStartUT, double spanEndUT,
            out string reason, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands,
            Func<double, double, bool, bool> alone, IReadOnlyList<TourTie> stations, bool lapsAsFlown, SpeedLimits limits, Func<string, double, Vector3d?> placeAt,
            bool atEachStop)
        {
            List<OrbitSegment> segments = FlownIn(recorded, spanStartUT, spanEndUT, false);
            if (segments.Count == 0)
                return Refuse(ReasonNoOrbits, out reason);
            string home = CommonParent(segments, bodies);
            TourBody sun = home == null || bodies.Find(home)?.Parent == null ? null : bodies.Find(bodies.Find(home).Parent);
            if (sun == null)
                return Refuse(ReasonNoCommonParent, out reason);
            var whole = new TourPiece { Planet = home };
            TourPlan Side(TourPiece piece) => new TourPlan
            {
                LeftOut = new List<string>(), Limits = limits, Root = sun.Name, RootMu = sun.Mu,
                StartUT = spanStartUT, EndUT = spanEndUT, Recorded = segments, lapsAsFlown = lapsAsFlown, Pieces = new[] { piece }, Arcs = new TourArc[0],
                FreeStart = new List<OrbitSegment>(), FreeEnd = new List<OrbitSegment>(), moonAims = new TourMoonAim[1], PassesAMoonAtHome = true,
            };
            List<TourWayThere> waits = TourWayThere.StopsAtHome(whole, segments, spanStartUT, spanEndUT, groundTouches, stations, stands, alone, bodies, placeAt);
            if (atEachStop)
            {
                // With no station to be in place the whole turns of the ground are as good, and every part is flown as it was.
                reason = waits.Count == 0 || stations == null || stations.Count == 0 ? ReasonNoStop : ReasonTooMuchInPlace;
                if (reason == ReasonNoStop)
                    return null;
                TourPlan flight = Side(whole);
                flight.MayTurnALittle = true;
                flight.TurnsFreelyAtItsMoon = segments.Where(s => s.bodyName != home).Select(s => s.bodyName).Distinct().Count() > 1;
                // Back from a moon the ship may also wait for a landing or a dock in a low orbit it flew.
                foreach (TourStay laps in LongLapsIn(flight, segments, groundTouches, stations, alone, bodies, true)
                    .Concat(PartsOfALapIn(segments, groundTouches, stations, alone, bodies)).ToList())
                {
                    int moon = segments.FindLastIndex(s => s.bodyName != home && s.startUT < laps.FromUT);
                    if (moon >= 0 && laps.Round.Value.bodyName == home && !waits.Exists(w => !w.Stay.IsLaps && w.Stay.AtUT > segments[moon].startUT && w.Moon == null && w.Stay.AtUT < laps.FromUT))
                        waits.Add(TourWayThere.In(laps));
                }
                waits.Sort((a, b) => b.Stay.AtUT.CompareTo(a.Stay.AtUT));
                TourWayThere last = TourWayThere.SplitAtHome(flight, whole, segments, waits, groundTouches, moonsMetByOthers, stations, alone, bodies, out TourPlan onward);
                if (last == null && !flight.TurnsFreelyAtItsMoon)
                {
                    flight.TurnsFreelyAtItsMoon = true;
                    last = TourWayThere.SplitAtHome(flight, whole, segments, waits, groundTouches, moonsMetByOthers, stations, alone, bodies, out onward);
                }
                if (last == null)
                    return null;
                reason = null;
                return onward;
            }
            foreach (TourStay laps in LongLapsIn(Side(whole), segments, groundTouches, stations, alone, bodies, false))
                waits.Add(TourWayThere.In(laps));
            waits.Sort((a, b) => b.Stay.MostCutSeconds.CompareTo(a.Stay.MostCutSeconds));
            reason = ReasonNoLongStop;
            foreach (TourWayThere wait in waits)
            {
                TourStay stay = wait.Stay;
                TourPlan before = Side(new TourPiece { Planet = home, UntilUT = stay.AtUT, CountedFromUT = stay.AtUT }),
                    after = Side(new TourPiece { Planet = home, FromUT = stay.AtUT, CountedFromUT = stay.AtUT });
                before.EndUT = stay.AtUT;
                if (!before.TryReadSide(stay, groundTouches, moonsMetByOthers, stations, alone, bodies) || !after.TryReadSide(stay, groundTouches, moonsMetByOthers, stations, alone, bodies)
                    || !wait.TryTakeSide(before, bodies) || !((after.WayOn = TourSide.Read(after, stay.AtUT, bodies)) is TourSide wayOn))
                {
                    reason = ReasonTooMuchInPlace;
                    continue;
                }
                // An orbit turned about the axis of a tilted station does not go on where the other side has it.
                if (stay.IsLaps && (before.TiltsWhatGoesRound(stay.Round.Value.bodyName) || after.TiltsWhatGoesRound(stay.Round.Value.bodyName)))
                {
                    reason = ReasonTiltsTheLaps;
                    continue;
                }
                // Laps end where they end: one of the two then has to come at any time.
                if (stay.IsLaps && !wait.AnyTimeWillDo && !wayOn.AnyTimeWillDo)
                    continue;
                double lapsSeconds = !stay.IsLaps ? 0.0 : (wayOn.AnyTimeWillDo ? wayOn : wait.Side).MeetsLapsWithinSeconds(stay.LapSeconds, bodies);
                if (!(stay.MostCutSeconds > lapsSeconds + wait.WaitsForSeconds(bodies) + (wayOn.AnyTimeWillDo ? 0.0 : wayOn.StepSeconds(bodies)) + LeastLongWaitSeconds))
                    continue;
                after.WayThere = wait;
                reason = null;
                return after;
            }
            return null;
        }

        /// <summary>Makes this the way on from <paramref name="last"/>, the last stop <paramref name="flight"/> waits at. False when a turn and a time cannot
        /// have all of it in place.</summary>
        internal bool GoesOnFrom(TourWayThere last, TourPlan flight, ITourBodies bodies)
        {
            Pieces[0].UntilUT = new TourPiece().UntilUT;
            Pieces[0].CountedFromUT = last.Stay.AtUT;
            StartUT = flight.StartUT;
            EndUT = flight.EndUT;
            Recorded = flight.Recorded;
            WayThere = last;
            Pieces[0].Cuts.RemoveAll(cut => cut.StartUT < last.Stay.UntilUT);
            return (WayOn = TourSide.Read(this, last.Stay.AtUT, bodies)) != null && last.GoesOnAsRoundAs(WayOn, bodies);
        }

        private bool TiltsWhatGoesRound(string body) => body == Pieces[0].Planet ? Pieces[0].Axis.HasValue : Pieces[0].MoonAxis.HasValue && Pieces[0].MoonOfTheAxis == body;

        // What a launch may still have to wait at the stop counts too. A wait less than this longer than that is left to the methods that leave
        // laps out to meet a station or a moon: they launch as often.
        private const double LeastLongWaitSeconds = 21600.0;

        // The laps in one round, level orbit while nothing else of the mission is flown: the ship may leave such an orbit anywhere.
        private static IEnumerable<TourStay> LongLapsIn(TourPlan plan, List<OrbitSegment> segments, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<TourTie> stations, Func<double, double, bool, bool> alone, ITourBodies bodies, bool onTheWayHome)
        {
            var partings = new TourPartings();
            foreach (ReaimLoiterCompressor.LoiterRun laps in plan.LapsIn(segments, bodies))
                foreach (KeyValuePair<double, double> part in BetweenDocks(laps, stations, partings).SelectMany(stay => InOnePlane(stay, segments)))
                {
                    long whole = (long)Math.Floor((part.Value - part.Key) / laps.PeriodSeconds);
                    double end = part.Key + whole * laps.PeriodSeconds;
                    // Home from a moon the ship waits for less than a lap: with a part of one flown besides, all the whole ones may be left out.
                    double over = onTheWayHome && part.Value - end > LeastPartOfALap * laps.PeriodSeconds ? 0.5 * Math.Min(part.Value - end, laps.PeriodSeconds) : 0.0;
                    int on = segments.FindIndex(s => part.Key >= s.startUT && part.Key < s.endUT);
                    if (whole < (onTheWayHome ? 1 : 2) || on < 0 || EndsRoundIt(segments, laps.BodyName, part.Value, groundTouches, stations) || DockedWith(stations, part.Key, part.Value, out _, out _) != null || !alone(part.Key, end + over, true)
                        // A burn into another plane may come among laps that are as long before it as after it.
                        || segments.Exists(s => s.endUT > part.Key && s.startUT < end + over && !LowOrbitWait.IsLevel(s))
                        || !TryCircleAt(segments, part.Key, bodies.Find(laps.BodyName).Mu, out OrbitSegment circle))
                        continue;
                    OrbitSegment untilTheWait = segments[on];
                    untilTheWait.endUT = part.Key;
                    if (LowOrbitWait.AtTheEndOf(untilTheWait, 0u, bodies.Find(laps.BodyName).Mu) is LowOrbitWait leaves)
                        yield return new TourStay
                        {
                            FromUT = part.Key, UntilUT = end, LapSeconds = laps.PeriodSeconds, MostCutSeconds = (over > 0.0 ? whole : whole - 1) * laps.PeriodSeconds, CutsAfterSeconds = over, Round = circle,
                            Leaves = leaves,
                        };
                }
        }

        // A stay in an orbit cut where a burn moves its plane: laps left out over that burn would end in another plane than they began in.
        private static IEnumerable<KeyValuePair<double, double>> InOnePlane(KeyValuePair<double, double> stay, List<OrbitSegment> segments)
        {
            double from = stay.Key, until = stay.Value;
            OrbitSegment? first = null;
            foreach (OrbitSegment s in segments)
            {
                if (s.endUT <= stay.Key || s.startUT >= stay.Value)
                    continue;
                if (first.HasValue && !IsInThePlaneOf(first.Value, s))
                {
                    yield return new KeyValuePair<double, double>(from, until);
                    from = s.startUT;
                    first = s;
                }
                first = first ?? s;
                until = Math.Min(s.endUT, stay.Value);
            }
            yield return new KeyValuePair<double, double>(from, stay.Value);
        }

        private static bool IsInThePlaneOf(OrbitSegment one, OrbitSegment other)
            => (TrajectoryMath.AxisTurn.OrbitNormal(one.inclination, one.longitudeOfAscendingNode) - TrajectoryMath.AxisTurn.OrbitNormal(other.inclination, other.longitudeOfAscendingNode)).magnitude
                * one.semiMajorAxis <= ReaimLoiterCompressor.KeptLapMissMeters;

        // The same of an orbit the ship was in for less than a lap: it waits where it comes into it, on a circle, and flies all of what was recorded.
        private static IEnumerable<TourStay> PartsOfALapIn(List<OrbitSegment> segments, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<TourTie> stations, Func<double, double, bool, bool> alone, ITourBodies bodies)
        {
            for (int i = 0, next; i < segments.Count; i = next)
            {
                OrbitSegment first = segments[i];
                double endUT = first.endUT;
                for (next = i + 1; next < segments.Count && segments[next].bodyName == first.bodyName && !segments[next].isPredicted
                    && IsInThePlaneOf(first, segments[next]) && Math.Abs(segments[next].semiMajorAxis - first.semiMajorAxis) <= SameOrbitShare * first.semiMajorAxis; next++)
                    endUT = segments[next].endUT;
                double mu = bodies.Find(first.bodyName)?.Mu ?? double.NaN;
                if (first.isPredicted || !LowOrbitWait.IsRound(first) || !LowOrbitWait.IsLevel(first) || !TryCircleAt(segments, first.startUT, mu, out OrbitSegment circle)
                    || endUT - first.startUT >= ReaimLoiterCompressor.OrbitalPeriod(first.semiMajorAxis, mu) || EndsRoundIt(segments, first.bodyName, endUT, groundTouches, stations)
                    || DockedWith(stations, first.startUT, endUT, out _, out _) != null || !alone(first.startUT - ClearOfADockSeconds, first.startUT + ClearOfADockSeconds, true))
                    continue;
                OrbitSegment untilTheWait = first;
                untilTheWait.endUT = first.startUT;
                if (LowOrbitWait.AtTheEndOf(untilTheWait, 0u, mu) is LowOrbitWait leaves)
                    yield return new TourStay { FromUT = first.startUT, UntilUT = first.startUT, LapSeconds = circle.endUT - circle.startUT, Round = circle, Leaves = leaves };
            }
        }

        // The orbit a flight ends in is its end, not a wait: nothing it lands on or docks with comes after, and no other orbit.
        private static bool EndsRoundIt(List<OrbitSegment> segments, string round, double afterUT,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<TourTie> stations)
        {
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                if (groundTouches[i].Value >= afterUT)
                    return false;
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].RecordedUT >= afterUT)
                    return false;
            double size = segments.FindLast(s => s.startUT < afterUT).semiMajorAxis;
            return !segments.Exists(s => s.endUT > afterUT + ClearOfADockSeconds
                && (s.bodyName != round || !(Math.Abs(s.semiMajorAxis - size) <= SameOrbitShare * size)));
        }

        private const double SameOrbitShare = 0.01, LeastPartOfALap = 0.05;

        // What has to be in place in the one piece of this plan, before or after the wait. False when no turn and time can do.
        private bool TryReadSide(TourStay stay, IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers,
            IReadOnlyList<TourTie> stations, Func<double, double, bool, bool> alone, ITourBodies bodies)
        {
            TourPiece piece = Pieces[0];
            var partings = new TourPartings();
            List<OrbitSegment> run = Between((List<OrbitSegment>)Recorded, piece);
            var grounds = new List<KeyValuePair<string, double>>();
            var withTheirMoon = new List<KeyValuePair<string, double>>();
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                if (groundTouches[i].Value >= piece.FromUT && groundTouches[i].Value <= piece.UntilUT)
                    (groundTouches[i].Key != piece.Planet && bodies.Find(groundTouches[i].Key) is TourBody on && TourWayThere.KeepsItsSide(on) ? withTheirMoon : grounds).Add(groundTouches[i]);
            LowOrbit = LowOrbitBeforeTheMoon(piece, run, grounds.FindAll(touch => touch.Key == piece.Planet), moonsMetByOthers, alone, bodies, partings);
            if (LowOrbit != null)
            {
                LaunchGround = GroundTie(FirstIn(grounds, piece));
                grounds.RemoveAll(touch => touch.Key == piece.Planet);
                if (LowOrbit.LeaveUT > stay.AtUT)
                    piece.CountedFromUT = LowOrbit.LeaveUT;
            }
            waitsBetweenGroundAndStation = true;
            if (ReadTiesAndCuts(this, piece, run, stay.UntilUT, grounds, moonsMetByOthers, stations, bodies, partings) != null)
                return false;
            foreach (KeyValuePair<string, double> touch in withTheirMoon)
                if (!piece.Ties.Exists(tie => !tie.IsExact && tie.Body == touch.Key))
                    piece.Ties.Add(new TourTie { Body = touch.Key, RecordedUT = touch.Value });
            // One moon at a time comes to where a turn has it.
            string moon = piece.Ties.Find(tie => !tie.IsExact).Body;
            if (piece.Ties.Exists(tie => !tie.IsExact && tie.Body != moon))
                return false;
            // The ground of a moon comes round about its pole, a tilted station there about its own axis. And on a stretched orbit (Ike) the
            // moon is ahead of its ground, or behind it, by what the turn that has the moon in place does not tell.
            if (withTheirMoon.Count > 0 && (piece.MoonAxis.HasValue || withTheirMoon.Exists(touch => bodies.Find(touch.Key).Orbit.Eccentricity > EvenPaceEccentricity)))
                return false;
            // Laps before a landing are kept: the ground goes on under them. And the clock cannot stand at a time a launch leaves out.
            piece.Cuts.RemoveAll(cut => withTheirMoon.Exists(touch => touch.Value > cut.StartUT)
                || LowOrbit != null && LowOrbit.LeaveUT > cut.StartUT && LowOrbit.LeaveUT <= cut.StartUT + cut.LengthSeconds
                // The wait is made shorter as a whole.
                || cut.StartUT < stay.UntilUT && cut.StartUT + cut.LengthSeconds > stay.FromUT);
            return true;
        }

        private const double EvenPaceEccentricity = 1e-3;

        /// <summary>The moon that a side of a long wait comes to, passes or leaves and that a turn of the side does not lead to: one on a stretched or
        /// tilted orbit (Minmus), or with a tilted station, which turns what is flown there about its own axis. Null for none.</summary>
        internal string MoonOfTheSideToAimAt(ITourBodies bodies)
        {
            TourPiece piece = Pieces[0];
            TourBody moon = piece.Ties.Find(tie => !tie.IsExact).Body is string name ? bodies.Find(name) : null;
            // One that never leaves the moon is flown where that is.
            return moon != null && Between((List<OrbitSegment>)Recorded, piece).Exists(s => s.bodyName != moon.Name) && (TurnsFreelyAtItsMoon && MoonToMoon == null || piece.MoonAxis.HasValue || moon.StraysBy > NoticedShare * moon.SoiRadius) ? moon.Name : null;
        }

        // A station and the ground of its planet may both have to be in place: a launch waits until they are.
        private bool waitsBetweenGroundAndStation;
        // The same of two stations, on the way from the one to the other.
        internal bool WaitsBetweenStations { get; private set; }
        /// <summary>A flight that nothing else can time is flown where a turn has a station on another tilt nearly in place (<see cref="TourSide"/>).</summary>
        internal bool MayTurnALittle { get; private set; }
        internal bool LandsTurnedWithAStation { get; private set; }
        /// <summary>What is flown at the moon is turned to where its station or its ground is, whatever the way to it or from it is turned by: the coast
        /// is aimed there. So on a flight that stops at two moons.</summary>
        internal bool TurnsFreelyAtItsMoon { get; set; }
    }
}
