using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The way from home to a stop at one of its moons, of a flight that goes on from there to another planet
    /// (route-and-loop-rules.md, "Where a wait goes"): the ship stands on that moon, or stays docked at a station round it, for as
    /// long as the way on needs. So what was flown before the stop is turned and timed for itself: it comes to the moon where
    /// that is then, and leaves home at the last such time before the way on begins.
    /// </summary>
    internal sealed class TourWayThere
    {
        /// <summary>The way as a plan of one piece, which is counted from the middle of the stop.</summary>
        internal TourPlan Plan { get; private set; }
        internal TourPiece Piece => Plan.Pieces[0];
        internal TourStay Stay { get; private set; }
        internal string Moon { get; private set; }
        /// <summary>The orbit of the station the ship is docked with in the stop, through its place at the middle of it.</summary>
        internal OrbitSegment? Docked { get; private set; }

        // What says when the ship comes to the moon, next to the moon itself: its ground, a station, or the launch site of a ship
        // that waits in no low orbit. Null where any time will do.
        private TourTie? exact;

        private const double LeastStaySeconds = TourStay.KeptOnTheGroundSeconds, ClearOfADockSeconds = 1.0;
        // A moon this near to keeping its side to its planet has its ground in place whenever it is in place itself.
        private const double LockedShare = 1e-3;
        // What the way there waits for comes round in at most this share of the moon's lap: each pass of TryAim then halves what is left.
        private const double MostPaceShare = 0.5;

        /// <summary>One way there of a launch.</summary>
        internal sealed class FlownWay
        {
            /// <summary>The live time of the middle of the stop, how the way there is turned, and its wait in a low orbit.</summary>
            internal TourAim Aim;
            internal double StopUT => Aim.AnchorUT[0];
        }

        /// <summary>
        /// Splits the first piece of a flight, <paramref name="whole"/>, at the last stop at a moon that a launch may make
        /// longer: null when it has none, or when the way there needs two things in place that each want their own time. Then
        /// <paramref name="onward"/> is what is flown after it. Pure.
        /// </summary>
        /// <param name="placeAt">Where the ship was at a recorded time, from the centre of the body it was at; null when not known.</param>
        internal static TourWayThere Split(TourPlan plan, TourPiece whole, List<OrbitSegment> run, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone, ITourBodies bodies,
            Func<string, double, Vector3d?> placeAt, out TourPiece onward)
        {
            onward = null;
            int first = run.FindIndex(s => s.bodyName != whole.Planet);
            if (first <= 0 || alone == null)
                return null;
            foreach (TourWayThere way in StopsIn(whole, run, run[first].startUT, groundTouches, stations, stands, alone, bodies, placeAt))
            {
                List<OrbitSegment> flown = run.FindAll(s => s.startUT < way.Stay.AtUT);
                // Past another moon first, or back at one: only one of them would be in place.
                if (flown.Exists(s => s.bodyName != whole.Planet && s.bodyName != way.Moon) || flown[flown.Count - 1].bodyName != way.Moon
                    || flown.FindLastIndex(s => s.bodyName == whole.Planet) > first)
                    continue;
                bool isLocked = Math.Abs(bodies.Find(way.Moon).DaySeconds - bodies.Find(way.Moon).LapSeconds) < LockedShare * bodies.Find(way.Moon).LapSeconds;
                way.Plan = TourPlan.OfAWayThere(plan, whole, flown, way.Stay.AtUT, way.Moon, isLocked, groundTouches, moonsMetByOthers, stations, alone, bodies);
                if (way.Plan == null || !way.TryReadWhatSaysWhen(bodies))
                    continue;
                // The stop is made shorter as a whole: laps left out of the first half of it would go twice.
                way.Piece.Cuts.RemoveAll(cut => cut.StartUT + cut.LengthSeconds > way.Stay.FromUT);
                onward = new TourPiece { Planet = whole.Planet, FromUT = way.Stay.AtUT, UntilUT = whole.UntilUT, ExitUT = whole.ExitUT,
                    ExitPos = whole.ExitPos, ExitVel = whole.ExitVel, LeadOut = whole.LeadOut };
                return way;
            }
            return null;
        }

        private bool TryReadWhatSaysWhen(ITourBodies bodies)
        {
            foreach (TourTie tie in Piece.Ties)
                if (tie.IsExact)
                {
                    // One station at its dock and its undock, or one ground at two times, is one thing.
                    if (exact.HasValue && (exact.Value.Body != tie.Body || exact.Value.Station?.Pid != tie.Station?.Pid))
                        return false;
                    exact = exact ?? tie;
                }
            // The two are brought together by the one going round faster than the other. Ground that turns with the moon (Duna's with
            // Ike) never comes to where the moon is.
            if (exact.HasValue && !(StepSeconds(bodies) < MostPaceShare * Math.Abs(bodies.Find(Moon).LapSeconds)))
                return false;
            // What was flown before a wait in the low orbit is turned by another angle.
            return Plan.LowOrbit == null || !Piece.Ties.Exists(tie => tie.RecordedUT <= Plan.LowOrbit.LeaveUT);
        }

        // The stops at a moon of the planet, the last first: the times it stood on the ground, and those it was docked round the moon.
        private static List<TourWayThere> StopsIn(TourPiece whole, List<OrbitSegment> run, double fromUT, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<TourTie> stations, IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone,
            ITourBodies bodies, Func<string, double, Vector3d?> placeAt)
        {
            var stops = new List<TourWayThere>();
            for (int i = 0; stands != null && i < stands.Count; i++)
            {
                double from = stands[i].StartUT, until = stands[i].EndUT;
                if (!(from > fromUT && until < whole.ExitUT && until - from > LeastStaySeconds))
                    continue;
                string ground = null;
                for (int k = 0; groundTouches != null && k < groundTouches.Count; k++)
                    if (groundTouches[k].Value > fromUT && groundTouches[k].Value <= from + ClearOfADockSeconds)
                        ground = groundTouches[k].Key;
                if (IsAMoon(ground))
                    stops.Add(new TourWayThere { Moon = ground, Stay = TourStay.Standing(from, until) });
            }
            for (int i = 1; stations != null && i < stations.Count; i++)
            {
                TourTie dock = stations[i - 1], undock = stations[i];
                double from = dock.RecordedUT + ClearOfADockSeconds, until = undock.RecordedUT - ClearOfADockSeconds;
                if (dock.Undocks || !undock.Undocks || dock.Station.Pid != undock.Station.Pid || !IsAMoon(dock.Body)
                    || !(from > fromUT && until < whole.ExitUT && until - from > LeastStaySeconds) || !alone(from, until, true))
                    continue;
                TourStay stay = TourStay.Standing(from, until);
                stay.OnTheGround = false;
                stay.IsBesideAStation = stay.IsDocked = true;
                if (TryDockedOrbit(run, dock, stay.AtUT, bodies.Find(dock.Body).Mu, placeAt, out OrbitSegment docked))
                    stops.Add(new TourWayThere { Moon = dock.Body, Stay = stay, Docked = docked });
            }
            stops.Sort((a, b) => b.Stay.AtUT.CompareTo(a.Stay.AtUT));
            return stops;

            bool IsAMoon(string body) => body != null && body != whole.Planet && bodies.Find(body)?.Parent == whole.Planet;
        }

        // The orbit the docked pair is on, a lap as long as the station's is now: it goes round for days, and has to be where the
        // station is at the end.
        private static bool TryDockedOrbit(List<OrbitSegment> run, in TourTie dock, double ut, double mu, Func<string, double, Vector3d?> placeAt, out OrbitSegment docked)
        {
            docked = default;
            string body = dock.Body;
            Vector3d? place = null;
            Vector3d velocity = Vector3d.zero;
            int on = run.FindIndex(s => s.bodyName == body && ut >= s.startUT && ut < s.endUT);
            if (on >= 0 && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(run[on], mu, out TwoBodyOrbit flown))
            {
                flown.GetStateAtUT(ut, out Vector3d position, out velocity);
                place = position;
            }
            else if (dock.Station.TryVelocityAt(dock.RecordedUT, ut, mu, out velocity))
                place = placeAt?.Invoke(body, ut);
            double a = Math.Pow(mu * dock.Station.LapSeconds * dock.Station.LapSeconds / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
            double square = place.HasValue ? mu * (2.0 / place.Value.magnitude - 1.0 / a) : 0.0;
            if (!(square > 0.0) || !TwoBodyOrbit.TryCreate(place.Value, velocity.normalized * Math.Sqrt(square), mu, ut, out TwoBodyOrbit round))
                return false;
            docked = BallisticExtrapolator.CreateSegmentStoredFrame(round, body, ut, ut + round.Period);
            return true;
        }

        // ------------------------------------------------------------------ one launch

        /// <summary>How much sooner than the stop ends a ship has to be able to launch, at the most.</summary>
        internal double MostLeadSeconds(TourAimer aimer) => -Piece.PlayedSinceAnchor(Plan.StartUT) + aimer.MostInLowOrbitSeconds + StepSeconds(aimer.Bodies);

        // The next time all is in place again, or some step where any time will do.
        private double StepSeconds(ITourBodies bodies) => exact.HasValue ? Math.Abs(exact.Value.ComesBackSeconds(bodies.Find(exact.Value.Body))) : 3600.0;

        // Turns and times are solved to this, degrees: a moon of 12,000 km then stands within a metre.
        private const double SettledDeg = 1e-6;
        private const int MostPasses = 60, MostTries = 12;

        /// <summary>
        /// The last way there that comes to the stop no later than <paramref name="latestUT"/> (the live time of its middle) and
        /// launches no sooner than <paramref name="notBeforeUT"/>; null when there is none. Where the moon can hardly be reached
        /// then an earlier time is looked at. Pure.
        /// </summary>
        internal FlownWay Find(TourAimer aimer, double latestUT, double notBeforeUT)
        {
            FlownWay last = null;
            double at = latestUT, step = StepSeconds(aimer.Bodies);
            for (int tried = 0; tried < MostTries; tried++, at -= step)
            {
                if (!TryAim(aimer, at, out TourAim aim))
                    return last;
                for (int late = 0; aim.AnchorUT[0] > latestUT + TourAimer.StayRoundsSeconds; late++)
                    if (late == MostTries || !TryAim(aimer, at -= step, out aim))
                        return last;
                if (!aimer.TryWaitInLowOrbit(aim))
                    continue;
                if (LaunchUT(aim) < notBeforeUT)
                    return last;
                if (aimer.ReachesItsMoons(aim))
                    return new FlownWay { Aim = aim };
                aim.CornerDeg = TourSearch.OutOfReachDeg;
                last = last ?? new FlownWay { Aim = aim };
            }
            return last;
        }

        internal double LaunchUT(TourAim aim) => aim.AnchorUT[0] + Piece.PlayedSinceAnchor(Plan.StartUT) - (aim.LowOrbit?.Seconds ?? 0.0);

        // The time nearest to this at which all is in place, and the turn that has the moon in place then.
        private bool TryAim(TourAimer aimer, double nearUT, out TourAim aim)
        {
            aim = new TourAim(new[] { nearUT }) { Limits = Plan.Limits };
            double turnDeg = 0.0;
            for (int pass = 0; pass < MostPasses; pass++)
            {
                if (!TryTurnToTheMoon(aimer, aim.AnchorUT[0], ref turnDeg))
                    return false;
                double lag = exact.HasValue ? aimer.ExactLagDeg(0, exact.Value, aim.AnchorUT[0], turnDeg) : 0.0;
                if (Math.Abs(lag) <= SettledDeg)
                {
                    aim.TurnDeg[0] = turnDeg;
                    aim.Turn[0] = TrajectoryMath.AxisTurn.About(TourAimer.Pole, turnDeg);
                    return true;
                }
                aim.AnchorUT[0] += lag / 360.0 * exact.Value.ComesBackSeconds(aimer.Bodies.Find(exact.Value.Body));
            }
            return false;
        }

        private bool TryTurnToTheMoon(TourAimer aimer, double stopUT, ref double turnDeg)
        {
            TourTie moon = Piece.Ties.Find(tie => !tie.IsExact);
            double way = Math.Sign(TourAimer.BearingRateDeg(aimer.Bodies.Find(Moon)));
            // Without an aim the lag is said round the pole, and with one in degrees of the moon's own lap.
            if (Plan.MoonAims[0] == null)
                way = 1.0;
            for (int pass = 0; pass < MostPasses; pass++)
            {
                double lag = aimer.MoonLagDeg(0, moon, stopUT, turnDeg);
                turnDeg = TourAimer.Wrap180(turnDeg - way * lag);
                if (Math.Abs(lag) <= SettledDeg)
                    return true;
            }
            return false;
        }

        internal ulong Mix(ulong digest)
        {
            digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, Moon), Stay.FromUT), Stay.UntilUT);
            digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, Plan.LowOrbit?.LeaveUT ?? 0.0), Plan.MoonAims[0] != null ? 1 : 0);
            foreach (GhostPlaybackLogic.LoopCut cut in Piece.Cuts)
                digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, cut.StartUT), cut.LengthSeconds);
            return digest;
        }
    }
}
