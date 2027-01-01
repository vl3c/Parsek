using System;
using System.Collections.Generic;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// One launch of a tour as the loop clock and the drawing take it (docs/dev/plans/plan-slingshot-missions.md
    /// section 3). Everything is said in recorded time: the clock leaves out the laps of the pieces and what an
    /// arc is shorter than recorded, and stands still in an arc that is longer while the ship flies on along it.
    /// </summary>
    internal sealed class TourLaunch
    {
        /// <summary>The part of an arc before a cut or a wait is drawn this long past it: an orbit is looked up
        /// by [start, end), and while the clock stands it has to find the one the ship is on. As short as the
        /// precision of a late game time allows, because for as long after the wait the ship is drawn where the wait
        /// began.</summary>
        internal const double PastTheHoldSeconds = 1e-5;

        /// <summary>A wait keeps this far from the bend of its arc: the ship flies on along one orbit meanwhile, and which
        /// one must not hang on how a time rounds.</summary>
        internal const double OffTheBendSeconds = 2.0;

        internal TourAim Aim { get; private set; }
        /// <summary>When the span starts, live.</summary>
        internal double LaunchUT { get; private set; }
        internal LaunchTimingEntry Timing { get; private set; }
        /// <summary>What is turned as one: a piece near a planet, or the part of the first one before a wait in its low orbit.</summary>
        internal struct TurnedPart
        {
            internal double FromUT, UntilUT;
            internal string Planet;
            internal TrajectoryMath.AxisTurn Turn;
            /// <summary>The moon where everything is turned by <see cref="AtTheMoon"/> instead; null for none.</summary>
            internal string Moon;
            internal TrajectoryMath.AxisTurn AtTheMoon;

            internal TrajectoryMath.AxisTurn TurnOn(string bodyName)
                => Moon != null && string.Equals(bodyName, Moon, StringComparison.Ordinal) ? AtTheMoon : Turn;
        }
        internal IReadOnlyList<TurnedPart> Parts { get; private set; }

        /// <summary>The ship's orbits, in recorded time and in the stored element frame.</summary>
        internal IReadOnlyList<OrbitSegment> Segments { get; private set; }

        /// <summary>Of a ship that parts from another one: up to here its first arc is drawn as the few orbits of
        /// <see cref="TourParting.LeaveAsFlown"/>, without a cut or a wait between them. NaN on every other launch.</summary>
        internal double LeavesUntilUT { get; private set; } = double.NaN;

        /// <summary>One that is over, of which a save kept no more than when it was.</summary>
        internal static TourLaunch Over(double launchUT, double runSeconds)
            => new TourLaunch
            {
                LaunchUT = launchUT, Parts = new List<TurnedPart>(), Segments = new List<OrbitSegment>(), beside = new List<StationStretch>(),
                Timing = new LaunchTimingEntry { WithinTolerance = true, Cuts = new List<LoopCut>(), EffectiveSpanSeconds = runSeconds },
            };

        /// <summary>
        /// Builds the launch of <paramref name="aim"/> over the plan's span. Pure.
        /// </summary>
        internal static TourLaunch Build(TourPlan plan, TourAim aim, ITourBodies bodies)
        {
            var cuts = new List<LoopCut>();
            var waits = new List<LoopInsert>();
            var drawn = new List<OrbitSegment>();
            List<TurnedPart> parts = PartsOf(plan, aim);
            AddLowOrbitAndStop(plan, aim, cuts, waits);
            List<StationStretch> beside = StretchesOf(plan, aim);
            foreach (TurnedPart part in parts)
                foreach (OrbitSegment s in plan.Recorded)
                    if (s.startUT >= part.FromUT && s.startUT < part.UntilUT)
                        drawn.Add(part.TurnOn(s.bodyName).Turn(s));
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                TourPiece piece = plan.Pieces[i];
                cuts.AddRange(piece.Cuts);
                if (i < plan.Arcs.Count && plan.Arcs[i].Stay != null)
                {
                    double longer = aim.AnchorUT[i + 1] - aim.AnchorUT[i] - plan.RecordedGap(i);
                    double part = plan.Arcs[i].Stay.Round.HasValue ? plan.PartOfALapSeconds(i, aim) : 0.0;
                    if (part > LeastStayChangeSeconds)
                        waits.Add(PartOfALap(plan.Arcs[i].Stay, part));
                    AddStay(plan.Arcs[i].Stay, longer - part, cuts, waits);
                }
                else if (i < plan.Arcs.Count)
                    AddArc(plan, aim, bodies, i, cuts, waits, drawn);
            }
            if (plan.StartsAtThePoint && plan.Pieces[0].ExitUT > plan.StartUT)
                drawn.Add(InRecordedTime(bodies.Find(TourParting.PointName).Orbit, plan.Root,
                    aim.AnchorUT[0] - plan.Pieces[0].AnchorUT, plan.StartUT, plan.Pieces[0].ExitUT));
            double leavesUntilUT = double.NaN;
            if (plan.StartsAtThePoint)
                leavesUntilUT = TourParting.LeaveAsFlown(plan, bodies.Find(TourParting.PointName).Orbit, drawn);
            foreach (StationStretch stretch in beside)
                AddBeside(plan, stretch, stretch.Visit.Coasts, stretch.Visit.Own, true, plan.StartUT, plan.EndUT, drawn);
            if (plan.FreeStart.Count > 0)
                AddFreeStart(plan, aim, bodies, drawn);
            if (plan.FreeEnd.Count > 0)
                AddFreeEnd(plan, aim, bodies, drawn);

            TourPiece first = plan.Pieces[0];
            return new TourLaunch
            {
                Aim = aim,
                LaunchUT = aim.WayThere != null ? plan.WayThere.LaunchUT(aim.WayThere.Aim)
                    : aim.AnchorUT[0] + first.PlayedSinceAnchor(plan.StartUT) - (aim.LowOrbit?.Seconds ?? 0.0),
                Parts = parts,
                beside = beside,
                Segments = drawn,
                LeavesUntilUT = leavesUntilUT,
                Timing = new LaunchTimingEntry
                {
                    WithinTolerance = TourSearch.Fits(aim),
                    Cuts = cuts,
                    Inserts = waits.Count > 0 ? waits : null,
                    EffectiveSpanSeconds = plan.EndUT - plan.StartUT - GhostPlaybackLogic.TotalCutLength(cuts)
                        + GhostPlaybackLogic.TotalInsertLength(waits),
                },
            };
        }

        // What is flown beside a station round the root, with how much later that is than recorded.
        private struct StationStretch
        {
            internal TourStationVisit Visit;
            internal double FromUT, UntilUT, LiveMinusRecorded;
        }

        private List<StationStretch> beside;

        /// <summary>Adds the orbits a ship of the mission other than its line flies beside such stations.</summary>
        internal void AddBesideStations(TourPlan plan, IReadOnlyList<OrbitSegment> recorded, TourShipPlaces places, double from, double until, List<OrbitSegment> to)
        {
            foreach (StationStretch stretch in beside)
                AddBeside(plan, stretch, recorded, places, false, from, until, to);
        }

        private static void AddBeside(TourPlan plan, in StationStretch stretch, IReadOnlyList<OrbitSegment> recorded, TourShipPlaces places, bool ends,
            double from, double until, List<OrbitSegment> to)
        {
            double start = Math.Max(from, stretch.FromUT), end = Math.Min(until, stretch.UntilUT);
            if (double.IsInfinity(start))
                start = plan.Recorded[0].startUT;
            if (double.IsInfinity(end))
                end = plan.Recorded[plan.Recorded.Count - 1].endUT;
            if (end > start)
                stretch.Visit.AddOrbits(to, recorded, places, ends, start, end, stretch.LiveMinusRecorded, plan.Root);
        }

        // While the clock stands in a stay the lookup finds the orbit before it.
        private static List<StationStretch> StretchesOf(TourPlan plan, TourAim aim)
        {
            var stretches = new List<StationStretch>();
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                TourPiece piece = plan.Pieces[i];
                if (piece.Station == null || i == 0 && plan.StartsAtThePoint)
                    continue;
                bool isAfter = i > 0 && plan.Arcs[i - 1].Stay != null, isBefore = i < plan.Arcs.Count && plan.Arcs[i].Stay != null;
                stretches.Add(new StationStretch
                {
                    Visit = piece.Station,
                    FromUT = piece.FromUT + (isAfter ? PastTheHoldSeconds : 0.0),
                    UntilUT = piece.UntilUT + (isBefore ? PastTheHoldSeconds : 0.0),
                    LiveMinusRecorded = aim.AnchorUT[i] - piece.AnchorUT,
                });
            }
            return stretches;
        }

        private static List<TurnedPart> PartsOf(TourPlan plan, TourAim aim)
        {
            List<TurnedPart> parts = aim.WayThere != null ? PartsOf(plan.WayThere.Plan, aim.WayThere.Aim) : new List<TurnedPart>();
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                double from = plan.Pieces[i].FromUT;
                if (plan.Pieces[i].Station != null)
                    continue;
                if (i == 0 && aim.LowOrbit != null)
                {
                    parts.Add(new TurnedPart { FromUT = from, UntilUT = plan.LowOrbit.LeaveUT, Planet = plan.Pieces[i].Planet,
                        Turn = TrajectoryMath.AxisTurn.About(TourAimer.Pole, aim.TurnDeg[i] - aim.LowOrbitDeg) });
                    from = plan.LowOrbit.LeaveUT;
                }
                TourPiece at = plan.Pieces[i];
                if (plan.MoonToMoon is TourMoonToMoon between)
                {
                    var turner = new TurnedPart { Planet = at.Planet, Turn = aim.Turn[i], Moon = at.MoonOfTheAxis,
                        AtTheMoon = at.MoonAxis.HasValue ? TrajectoryMath.AxisTurn.About(at.MoonAxis.Value, aim.TurnDeg[i]) : aim.Turn[i] };
                    var aimed = new TurnedPart { Planet = at.Planet, Turn = aim.Turn[i], Moon = between.Aimed, AtTheMoon = between.TurnAt(aim) };
                    TurnedPart first = between.LeavesTheAimed ? aimed : turner, then = between.LeavesTheAimed ? turner : aimed;
                    (first.FromUT, first.UntilUT, then.FromUT, then.UntilUT) = (from, between.HalfWayUT, between.HalfWayUT, at.EdgeUT);
                    parts.Add(first);
                    parts.Add(then);
                    continue;
                }
                double atTheMoonDeg = aim.TurnDeg[i] + aim.TurnedMoreAtTheMoonDeg;
                // Its ground goes round the pole, also where the way there is turned about a station's axis.
                bool turnsForItself = aim.TurnedMoreAtTheMoonDeg != 0.0 || at.Axis.HasValue;
                parts.Add(new TurnedPart { FromUT = from, UntilUT = at.EdgeUT, Planet = at.Planet, Turn = aim.Turn[i],
                    Moon = at.MoonOfTheAxis ?? (turnsForItself ? at.Ties.Find(tie => !tie.IsExact).Body : null),
                    AtTheMoon = at.MoonAxis.HasValue ? TrajectoryMath.AxisTurn.About(at.MoonAxis.Value, atTheMoonDeg)
                        : turnsForItself ? TrajectoryMath.AxisTurn.About(TourAimer.Pole, atTheMoonDeg) : aim.Turn[i] });
            }
            return parts;
        }

        // A stay made longer shows a lap, or a stretch of standing there, again and again; the ground turns under a clock that
        // stands still, but what stands on it does not fall behind.
        private static void AddStay(TourStay stay, double longer, List<LoopCut> cuts, List<LoopInsert> waits)
        {
            if (Math.Abs(longer) < LeastStayChangeSeconds)
                return;
            if (longer < 0.0)
                // The laps of a round orbit are left out a little after the clock stood there, so that it is before them then.
                cuts.Add(new LoopCut { StartUT = !stay.IsLaps ? stay.AtUT + 0.5 * longer : stay.FromUT + (stay.CutsAfterSeconds > 0.0 ? stay.CutsAfterSeconds : stay.Round.HasValue ? 0.5 * stay.LapSeconds : 0.0),
                    LengthSeconds = -longer });
            else
                waits.Add(new LoopInsert { AtUT = stay.AtUT, Seconds = longer, LapSeconds = stay.IsBesideAStation ? longer : stay.LapSeconds, Holds = !stay.IsLaps });
        }

        // The wait in the low orbit of what is flown after the stop near home, that stop, and the same of the way there.
        private static void AddLowOrbitAndStop(TourPlan plan, TourAim aim, List<LoopCut> cuts, List<LoopInsert> waits)
        {
            if (aim.WayThere != null)
                AddLowOrbitAndStop(plan.WayThere.Plan, aim.WayThere.Aim, cuts, waits);
            if (aim.LowOrbit != null)
                waits.Add(InThePieceBefore(aim.LowOrbit.ToInsert()));
            if (aim.WayThere != null)
                AddTheStop(plan, aim, cuts, waits);
        }

        // The stop at a moon near home lasts from when the ship comes there until the way on begins. Docked, it goes round with the
        // station meanwhile.
        private static void AddTheStop(TourPlan plan, TourAim aim, List<LoopCut> cuts, List<LoopInsert> waits)
        {
            TourWayThere there = plan.WayThere;
            cuts.AddRange(there.Piece.Cuts);
            double longer = plan.LeavesTheStopUT(aim) - aim.WayThere.StopUT;
            if (there.Stay.HasNoWholeLap)
            {
                if (longer > LeastStayChangeSeconds)
                    waits.Add(there.AllOfTheWait(aim.WayThere.Aim, aim, longer) is LadderCircling round ? InThePieceBefore(round.ToInsert()) : PartOfALap(there.Stay, longer));
                return;
            }
            if (there.Stay.IsLaps)
            {
                double part = there.PartOfALapSeconds(aim.WayThere.Aim, aim);
                if (part > LeastStayChangeSeconds)
                    waits.Add(there.PartOfALap(aim.WayThere.Aim, aim) is LadderCircling round ? InThePieceBefore(round.ToInsert()) : PartOfALap(there.Stay, part));
                AddStay(there.Stay, longer - part, cuts, waits);
                return;
            }
            if (!there.Docked.HasValue || longer < LeastStayChangeSeconds)
            {
                AddStay(there.Stay, longer, cuts, waits);
                return;
            }
            OrbitSegment docked = there.Docked.Value;
            double lap = docked.endUT - docked.startUT;
            docked.endUT = docked.startUT + longer;
            waits.Add(InThePieceBefore(new LoopInsert
                { AtUT = docked.startUT, Seconds = longer, LapSeconds = lap, Holds = true, Circling = true, Orbit = docked }));
        }

        // The clock stands where the piece before ends, and the ship goes on round from there to where the piece after
        // begins.
        private static LoopInsert PartOfALap(TourStay stay, double seconds)
        {
            OrbitSegment circle = stay.Round.Value;
            double lap = circle.endUT - circle.startUT;
            circle.endUT = circle.startUT + seconds;
            return InThePieceBefore(new LoopInsert
                { AtUT = circle.startUT, Seconds = seconds, LapSeconds = lap, Holds = true, Circling = true, Orbit = circle });
        }

        private static LoopInsert InThePieceBefore(LoopInsert circling)
        {
            circling.AtUT -= InThePieceBeforeSeconds;
            circling.Orbit.startUT -= InThePieceBeforeSeconds;
            circling.Orbit.endUT -= InThePieceBeforeSeconds;
            return circling;
        }

        // While the clock stands the ship is drawn with the piece before, also when the clock's own sums come out a little
        // late: a centimetre or two of its way.
        private const double InThePieceBeforeSeconds = 1e-5;

        // A stay as recorded comes out of late game times a little off.
        private const double LeastStayChangeSeconds = 1e-3;

        // An arc in the recorded time it takes the place of: the start of it as it is after the ship left, the end
        // as it is before the ship arrives, and between them a cut or a wait.
        private static void AddArc(
            TourPlan plan, TourAim aim, ITourBodies bodies, int a, List<LoopCut> cuts, List<LoopInsert> waits, List<OrbitSegment> drawn)
        {
            TourArc arc = plan.Arcs[a];
            double leftUT = aim.AnchorUT[a] + plan.Pieces[a].StaySeconds, arrivesUT = aim.AnchorUT[a + 1];
            plan.Pieces[a].LeadOut?.Fly(bodies.Find(plan.Pieces[a].Planet), aim.Turn[a], leftUT, plan.Root, drawn);
            if (arc.Burn != null)
            {
                double burnsUT = leftUT + aim.Bend[a].HingeSeconds;
                AddSide(plan, arc.Burn.Before, arc.Burn.FromUT, aim.StartPos[a], aim.StartVel[a], leftUT, burnsUT, cuts, waits, drawn);
                AddSide(plan, arc.Burn.After, arc.EndUT, aim.Bend[a].HingePos, aim.Bend[a].HingeVelOut, burnsUT, arrivesUT, cuts, waits, drawn);
                return;
            }
            double longer = arrivesUT - leftUT - arc.Seconds;
            double from = arc.StartUT, liveMinusRecorded = leftUT - arc.StartUT;
            if (longer < 0.0)
            {
                double stops = Math.Min(Math.Max(arc.CoastMiddleUT + 0.5 * longer, arc.StartUT), arc.EndUT + longer);
                cuts.Add(new LoopCut { StartUT = stops, LengthSeconds = -longer });
                AddStretch(plan, aim, a, leftUT, liveMinusRecorded, from, stops + PastTheHoldSeconds, drawn);
                from = stops - longer;
            }
            else if (longer > 0.0)
            {
                foreach (LoopInsert wait in Waits(arc, aim, a, longer))
                {
                    waits.Add(wait);
                    // While the clock stands the lookup finds the orbit before it.
                    AddStretch(plan, aim, a, leftUT, liveMinusRecorded, from, wait.AtUT + PastTheHoldSeconds, drawn);
                    from = wait.AtUT + PastTheHoldSeconds;
                    liveMinusRecorded += wait.Seconds;
                }
            }
            AddStretch(plan, aim, a, leftUT, arrivesUT - arc.EndUT, from, arc.EndUT, drawn);
        }

        // One side of a burn on an arc: up to it the clock is that of the ship that left, so the burn is played when it is made, and
        // from it that of the ship that arrives. Each makes up for its own time with one cut or wait, before the burn begins.
        private static void AddSide(TourPlan plan, in TourArc side, double coastEndsUT, Vector3d position, Vector3d velocity, double startsLiveUT, double endsLiveUT,
            List<LoopCut> cuts, List<LoopInsert> waits, List<OrbitSegment> drawn)
        {
            TwoBodyOrbit.TryCreate(position, velocity, plan.RootMu, startsLiveUT, out TwoBodyOrbit orbit);
            double longer = endsLiveUT - startsLiveUT - side.Seconds, stops = side.StartUT, goesOn = stops;
            if (longer < 0.0)
            {
                stops = Math.Max(Math.Min(Math.Max(side.CoastMiddleUT + 0.5 * longer, side.StartUT), coastEndsUT + longer), side.StartUT);
                goesOn = stops - longer;
                cuts.Add(new LoopCut { StartUT = stops, LengthSeconds = -longer });
            }
            else if (longer > 0.0)
            {
                stops = goesOn = side.CoastMiddleUT;
                waits.Add(Wait(stops, longer));
            }
            if (longer != 0.0)
                drawn.Add(InRecordedTime(orbit, plan.Root, startsLiveUT - side.StartUT, side.StartUT, stops + PastTheHoldSeconds));
            drawn.Add(InRecordedTime(orbit, plan.Root, endsLiveUT - side.EndUT, longer > 0.0 ? goesOn + PastTheHoldSeconds : goesOn, side.EndUT));
        }

        // Where the clock stands in an arc that is longer than recorded: in the middle of the coast, or moved to end before
        // the bend or to begin after it, whichever is nearer. In an arc more than twice as long as recorded there may be
        // no such place; then it stands twice, once until just before the bend and once from before it to after.
        private static IEnumerable<LoopInsert> Waits(TourArc arc, TourAim aim, int a, double longer)
        {
            double at = arc.CoastMiddleUT - arc.StartUT;
            if (aim.Hinge[a] != Vector3d.zero)
            {
                double bend = aim.Bend[a].HingeSeconds, before = bend - OffTheBendSeconds - longer, after = bend + OffTheBendSeconds;
                bool mayBefore = before >= 0.0, mayAfter = after <= arc.Seconds;
                if (at > before && at < after)
                {
                    if (!mayBefore && !mayAfter)
                    {
                        at = 0.25 * arc.Seconds;
                        double first = Math.Min(longer, bend - OffTheBendSeconds - at);
                        yield return Wait(arc.StartUT + at, first);
                        yield return Wait(arc.EndUT - at, longer - first);
                        yield break;
                    }
                    at = mayBefore && (!mayAfter || at - before <= after - at) ? before : after;
                }
            }
            yield return Wait(arc.StartUT + at, longer);
        }

        private static LoopInsert Wait(double atUT, double seconds)
            => new LoopInsert { AtUT = atUT, Seconds = seconds, LapSeconds = seconds, Holds = true };

        // A stretch of recorded time in an arc, as one orbit, or two where the arc bends in it.
        private static void AddStretch(TourPlan plan, TourAim aim, int a, double leftUT, double liveMinusRecorded,
            double from, double until, List<OrbitSegment> drawn)
        {
            TwoBodyOrbit.TryCreate(aim.StartPos[a], aim.StartVel[a], plan.RootMu, leftUT, out TwoBodyOrbit orbit);
            if (aim.Hinge[a] != Vector3d.zero)
            {
                double bendsLiveUT = leftUT + aim.Bend[a].HingeSeconds, bendsUT = bendsLiveUT - liveMinusRecorded;
                if (bendsUT > from && bendsUT < until)
                {
                    drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, bendsUT));
                    from = bendsUT;
                }
                if (bendsUT <= from)
                    TwoBodyOrbit.TryCreate(aim.Bend[a].HingePos, aim.Bend[a].HingeVelOut, plan.RootMu, bendsLiveUT, out orbit);
            }
            if (until > from)
                drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, until));
        }

        /// <summary>The orbit round the root of a ship that leaves the space of <paramref name="planet"/> along
        /// <paramref name="way"/>: at <paramref name="leavesUT"/> of the recording, which is <paramref name="liveUT"/> of the
        /// launch, up to <paramref name="untilUT"/> of the recording. Pure.</summary>
        internal static bool TryLeave(
            TourBody planet, double rootMu, in OrbitSegment way, double leavesUT, double liveUT, double untilUT, out OrbitSegment round)
        {
            round = default(OrbitSegment);
            if (planet == null || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way, planet.Mu, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(leavesUT, out Vector3d position, out Vector3d velocity);
            planet.StateAt(liveUT, out Vector3d planetAt, out Vector3d planetVelocity);
            if (!TwoBodyOrbit.TryCreate(planetAt + position, planetVelocity + velocity, rootMu, liveUT, out orbit))
                return false;
            round = InRecordedTime(orbit, planet.Parent, liveUT - leavesUT, leavesUT, untilUT);
            round.isPredicted = true;
            return true;
        }

        internal static OrbitSegment InRecordedTime(TwoBodyOrbit orbit, string root, double liveMinusRecorded, double from, double until)
        {
            orbit.Epoch -= liveMinusRecorded;
            OrbitSegment drawn = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, root, from, until);
            drawn.aimedClockSeconds = liveMinusRecorded;
            return drawn;
        }

        /// <summary>
        /// The orbit round the root that a ship of this launch is on from <paramref name="leavesUT"/>, where its predicted orbit
        /// <paramref name="way"/>, turned already, leads out of the space of a planet, to <paramref name="untilUT"/>. False for a
        /// ship that is at no planet of the flight there, and for one the flight left there before: past that its clock takes on
        /// the waits and cuts of the way to the next planet. Pure.
        /// </summary>
        internal bool TryFlyOut(TourPlan plan, ITourBodies bodies, in OrbitSegment way, double leavesUT, double untilUT, out OrbitSegment round)
        {
            round = default(OrbitSegment);
            int at = plan.PieceAt(way.startUT);
            TourBody planet = bodies.Find(way.bodyName);
            // Up to the stop at a moon near home the clock is that of the way there.
            TourWayThere there = null;
            TourWayThere.FlownWay flown = Aim.WayThere, on = null;
            foreach (TourWayThere stop in plan.WaysThere)
            {
                if (at == 0 && leavesUT < stop.Stay.AtUT)
                {
                    there = stop;
                    on = flown;
                }
                flown = flown.Aim.WayThere;
            }
            double leavesLiveUT = there != null ? on.StopUT + there.Piece.PlayedSinceAnchor(leavesUT)
                : at >= 0 ? Aim.AnchorUT[at] + plan.Pieces[at].PlayedSinceAnchor(leavesUT) : double.NaN;
            return at >= 0 && plan.PieceAt(leavesUT) == at && plan.Pieces[at].Station == null && planet != null
                && string.Equals(planet.Parent, plan.Root, StringComparison.Ordinal)
                && TryLeave(planet, plan.RootMu, way, leavesUT, leavesLiveUT, untilUT, out round);
        }

        // Out of the last piece for good: on along the orbit the turned way out leads to, each later burn as strong and as
        // late as flown, turned by as much as the ship is further round than it was.
        private static void AddFreeEnd(TourPlan plan, TourAim aim, ITourBodies bodies, List<OrbitSegment> drawn)
        {
            int last = plan.Pieces.Count - 1;
            TourPiece piece = plan.Pieces[last];
            double leftUT = aim.AnchorUT[last] + piece.StaySeconds;
            bodies.Find(piece.Planet).StateAt(leftUT, out Vector3d position, out Vector3d velocity);
            Vector3d Turned(Vector3d v) => piece.Station != null ? piece.Station.AsThen(v, piece.ExitUT, leftUT) : aim.Turn[last].Rotate(v);
            TwoBodyOrbit.TryCreate(
                position + Turned(piece.ExitPos), velocity + Turned(piece.ExitVel),
                plan.RootMu, leftUT, out TwoBodyOrbit orbit);
            double liveMinusRecorded = leftUT - piece.ExitUT, from = piece.ExitUT;
            for (int k = 1; k < plan.FreeEnd.Count; k++)
            {
                if (!TourBurns.TryBurn(plan.FreeEnd, k, plan.RootMu, out Vector3d at, out Vector3d burn))
                    continue;
                double burnUT = plan.FreeEnd[k].startUT;
                if (burnUT > from)
                    drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, burnUT));
                from = burnUT;
                orbit = TourBurns.AfterBurn(orbit, plan.RootMu, burnUT + liveMinusRecorded, at, burn);
            }
            // To the end of the flight: its last recorded orbit may end before the last of its samples does.
            double endUT = plan.FreeEnd[plan.FreeEnd.Count - 1].endUT;
            drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, double.IsInfinity(plan.EndUT) ? endUT : Math.Max(endUT, plan.EndUT)));
        }

        // The same to a first piece the ship came to from round the Sun, worked out backwards from the edge of the planet.
        private static void AddFreeStart(TourPlan plan, TourAim aim, ITourBodies bodies, List<OrbitSegment> drawn)
        {
            TourPiece piece = plan.Pieces[0];
            double comesUT = aim.AnchorUT[0];
            bodies.Find(piece.Planet).StateAt(comesUT, out Vector3d position, out Vector3d velocity);
            Vector3d Turned(Vector3d v) => piece.Station != null ? piece.Station.AsThen(v, piece.EntryUT, comesUT) : aim.Turn[0].Rotate(v);
            TwoBodyOrbit.TryCreate(
                position + Turned(piece.EntryPos), velocity + Turned(plan.FreeStartVel),
                plan.RootMu, comesUT, out TwoBodyOrbit orbit);
            double liveMinusRecorded = comesUT - piece.EntryUT, until = piece.EntryUT;
            for (int k = plan.FreeStart.Count - 1; k > 0; k--)
            {
                if (!TourBurns.TryBurn(plan.FreeStart, k, plan.RootMu, out Vector3d at, out Vector3d burn))
                    continue;
                double burnUT = plan.FreeStart[k].startUT;
                drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, burnUT, until));
                until = burnUT;
                orbit = TourBurns.AfterBurn(orbit, plan.RootMu, burnUT + liveMinusRecorded, at, -burn);
            }
            // From the start of the flight, which a ship not yet in warp is recorded through as samples alone.
            double startUT = plan.FreeStart[0].startUT;
            drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, double.IsInfinity(plan.StartUT) ? startUT : Math.Min(startUT, plan.StartUT), until));
        }
    }
}
