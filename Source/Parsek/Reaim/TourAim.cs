using System;
using AxisTurn = Parsek.TrajectoryMath.AxisTurn;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// One set of times of a tour with its arcs solved: how far each piece turns, and what does not fit at the
    /// edges (docs/dev/plans/plan-slingshot-missions.md section 2).
    /// </summary>
    internal sealed class TourAim
    {
        /// <summary>The live time of each piece's anchor (<see cref="TourPiece.AnchorUT"/>).</summary>
        internal double[] AnchorUT;
        /// <summary>How each piece is turned, and the angle where that is about the pole alone (degrees; NaN on a
        /// piece that is tipped too, <see cref="TourPiece.TurnsFreely"/>).</summary>
        internal AxisTurn[] Turn;
        internal double[] TurnDeg;
        /// <summary>The start and end of each arc: where, and how fast against the root.</summary>
        internal Vector3d[] StartPos, StartVel, EndPos, EndVel;
        /// <summary>The direction from the root in which an arc bends on its way, zero on one that does not
        /// (<see cref="BrokenPlaneTransfer"/>), and the bend itself.</summary>
        internal Vector3d[] Hinge;
        internal BrokenPlaneTransfer.Legs[] Bend;
        /// <summary>Where the burns of the arcs that keep one are; their two arcs are in <see cref="Bend"/>. Null without any.</summary>
        internal BurnPlace[] Burns;
        /// <summary>True for a piece whose arc coming in ends where it meets the sphere, not where the turned
        /// recorded way in begins: that point is behind the planet.</summary>
        internal bool[] JumpsIn;
        /// <summary>The speeds that do not fit at the edges and at the bends, all together, m/s.</summary>
        internal double SpeedMisfit;
        /// <summary>The most they may be on a launch that fits (<see cref="TourSearch.Fits"/>).</summary>
        internal SpeedLimits Limits;
        /// <summary>For each stay in a round orbit how much further round the ship leaves it than recorded, degrees from 0 to
        /// 360 the way it goes round.</summary>
        internal readonly double[] FurtherRoundDeg;
        /// <summary>The wait in the low orbit before the first planet's moon (<see cref="TourPlan.LowOrbit"/>), and how much less
        /// than the first piece the flight up to it is turned. Set once the times are exact.</summary>
        internal LadderCircling LowOrbit;
        internal double LowOrbitDeg;
        /// <summary>By how much more what is flown at the moon is turned than the way there (<see cref="TourSide"/>).</summary>
        internal double TurnedMoreAtTheMoonDeg;
        /// <summary>The same where the coast to that moon or from it is aimed to go with it.</summary>
        internal double AimedMoreAtTheMoonDeg(TourPlan plan) => plan.TurnsFreelyAtItsMoon ? TurnedMoreAtTheMoonDeg : 0.0;
        /// <summary>How far what is flown at the aimed one of two moons is turned (<see cref="TourMoonToMoon"/>).</summary>
        internal double TurnedAtTheAimedDeg;
        /// <summary>Of the times it was looked for none has the aimed moon in reach, and this one asks least.</summary>
        internal bool AsNearAsItComes;
        /// <summary>By how much a stop near home is not in place, as a share of what may lack (<see cref="TourSide.Last"/>); 0 where all is.</summary>
        internal double Lacks;
        /// <summary>The way to the stop near home it begins with (<see cref="TourPlan.WayThere"/>), null on every other flight.</summary>
        internal TourWayThere.FlownWay WayThere;
        /// <summary>The largest corner at an edge or bend on the way, or miss of a moon, degrees.</summary>
        internal double CornerDeg;
        /// <summary>True when no coast leads to a moon it is aimed at, whatever the burn: the ship steps at its edge.</summary>
        internal bool StepsAtAMoon;

        internal TourAim(double[] anchorUT)
        {
            AnchorUT = anchorUT;
            int n = anchorUT.Length;
            Turn = new AxisTurn[n];
            TurnDeg = new double[n];
            JumpsIn = new bool[n];
            StartPos = new Vector3d[n - 1];
            StartVel = new Vector3d[n - 1];
            EndPos = new Vector3d[n - 1];
            EndVel = new Vector3d[n - 1];
            Hinge = new Vector3d[n - 1];
            FurtherRoundDeg = new double[n - 1];
            Bend = new BrokenPlaneTransfer.Legs[n - 1];
        }
    }

    /// <summary>Solves the arcs of a <see cref="TourPlan"/> for given times. Pure over its bodies.</summary>
    internal sealed partial class TourAimer
    {
        // The turned edge points move with the turns and the turns with the arcs. They are solved in turn until no
        // point moves by a metre more; the points move an arc's ends by thousandths of its length, so that takes
        // few passes, but for an arc close to half a lap that has no bend.
        private const int MostEdgePasses = 60;
        private const double EdgeSettledMetres = 1.0;

        internal readonly TourPlan Plan;
        internal readonly ITourBodies Bodies;
        internal readonly TourBody[] Planets;
        private readonly double[] entrySpeed, exitSpeed, bend;
        // The normal of each planet's orbit, all on the side of the pole, and per arc the turn that lays the second planet's orbit into the
        // plane of the first.
        private readonly Vector3d[] normal;
        private readonly AxisTurn[] unroll, rollBack;
        private readonly double[] tilt; // between the two planes, radians
        /// <summary>How many arcs were solved, for the measured cost.</summary>
        internal long Solves;

        // Of a ship that parts from another one: how its first piece is turned, for that is the other one's.
        private readonly AxisTurn? startTurn;
        /// <summary>The live time of its first anchor then, which nothing moves; NaN for a ship that launches when it likes.</summary>
        internal readonly double StartsUT = double.NaN;
        internal bool StartIsGiven => !double.IsNaN(StartsUT);

        internal TourAimer(TourPlan plan, ITourBodies bodies, TourParting from = null)
        {
            Plan = plan;
            Bodies = bodies;
            if (from != null)
            {
                Bodies = from.WithThePoint(bodies);
                startTurn = from.Turn;
                StartsUT = from.AnchorUT;
            }
            bodies = Bodies;
            Planets = new TourBody[plan.Pieces.Count];
            normal = new Vector3d[Planets.Length];
            unroll = new AxisTurn[Planets.Length - 1];
            rollBack = new AxisTurn[Planets.Length - 1];
            tilt = new double[Planets.Length - 1];
            entrySpeed = new double[Planets.Length];
            exitSpeed = new double[Planets.Length];
            bend = new double[Planets.Length];
            for (int i = 0; i < Planets.Length; i++)
            {
                TourPiece p = plan.Pieces[i];
                Planets[i] = bodies.Find(p.Planet);
                entrySpeed[i] = p.EntryVel.magnitude;
                exitSpeed[i] = p.ExitVel.magnitude;
                bend[i] = p.Station == null && p.ComesIn && p.GoesOut ? KeptFirstLeg.BendDegrees(p.EntryVel, p.ExitVel) : 0.0;
                Planets[i].StateAt(0.0, out Vector3d position, out Vector3d velocity);
                normal[i] = Vector3d.Cross(position, velocity).normalized;
                // A planet that goes round the other way: only the plane counts here, and TourArc.Prograde is said
                // of the pole.
                if (i == 0 ? normal[i].z < 0.0 : Vector3d.Dot(normal[i - 1], normal[i]) < 0.0)
                    normal[i] = -normal[i];
                if (i == 0)
                    continue;
                unroll[i - 1] = AxisTurn.Shortest(normal[i], normal[i - 1]);
                tilt[i - 1] = KeptFirstLeg.BendDegrees(normal[i - 1], normal[i]) * Math.PI / 180.0;
                rollBack[i - 1] = AxisTurn.Shortest(normal[i - 1], normal[i]);
            }
            ReadBurns();
        }

        internal double ExitUT(double[] anchors, int piece) => anchors[piece] + Plan.Pieces[piece].StaySeconds;

        /// <summary>
        /// The arc as it were if both planets went round in one plane, each speed said in its own planet's. The tilt
        /// between two planets costs little when the arc bends on its way, but one flat arc stands almost
        /// upright on both planes when they are half a lap apart; this is what the search looks at first.
        /// </summary>
        private bool SolveUnrolled(int arc, Vector3d r1, Vector3d r2, double seconds, out Vector3d v1, out Vector3d v2)
        {
            Solves++;
            if (!UvLambert.SolveFast(Plan.RootMu, r1, unroll[arc].Rotate(r2), seconds, Plan.Arcs[arc].Prograde, normal[arc], out v1, out v2))
                return false;
            v2 = rollBack[arc].Rotate(v2);
            return true;
        }

        private bool Solve(int arc, Vector3d r1, Vector3d r2, double seconds, Vector3d hinge,
            out Vector3d v1, out Vector3d v2, out BrokenPlaneTransfer.Legs legs)
        {
            Solves++;
            legs = default;
            if (hinge == Vector3d.zero)
                return UvLambert.SolveFast(Plan.RootMu, r1, r2, seconds, Plan.Arcs[arc].Prograde, Vector3d.zero, out v1, out v2);
            bool solved = BrokenPlaneTransfer.TrySolve(FastTransferSolver.Default, Plan.RootMu, r1, r2, seconds, Sweep(arc), hinge, out legs);
            v1 = legs.V1;
            v2 = legs.V2;
            return solved;
        }

        // The speed, out of one per arc, at which the ship comes to what turns with this piece as one, or leaves it; none
        // where that begins or ends the flight or stands on the ground.
        private Vector3d? Into(int piece, Vector3d?[] arriving)
        {
            while (piece > 0 && Plan.TurnAsOne(piece - 1))
                piece--;
            return piece > 0 ? arriving[piece - 1] : null;
        }

        private Vector3d? OutOf(int piece, Vector3d?[] leaving)
        {
            while (piece < Plan.Arcs.Count && Plan.TurnAsOne(piece))
                piece++;
            return piece < Plan.Arcs.Count ? leaving[piece] : null;
        }

        /// <summary>True when every stay is at least as long as it has to be, and every arc takes some time.</summary>
        internal bool InOrder(double[] anchors)
        {
            for (int a = 0; a < Plan.Arcs.Count; a++)
                if (!(Plan.Arcs[a].Stay != null
                        ? anchors[a + 1] - anchors[a] >= Plan.LeastGap(a) - StayRoundsSeconds : anchors[a + 1] > ExitUT(anchors, a)))
                    return false;
            return true;
        }

        /// <summary>How far off its flown time the arc that is furthest off is, as a share of it.</summary>
        internal double WorstTimeShare(double[] anchors)
        {
            double worst = 0.0;
            for (int a = 0; a < Plan.Arcs.Count; a++)
                if (Plan.Arcs[a].Stay == null)
                    worst = Math.Max(worst, Math.Abs((anchors[a + 1] - ExitUT(anchors, a)) / Plan.Arcs[a].PartTurnSeconds - 1.0));
            return worst;
        }

        /// <summary>The share of its flown time an arc may be off, infinity for no limit, and what more than that costs, m/s:
        /// a slope back into it, for a time moved to where the ground stands right may lie a little outside.</summary>
        internal double TimeShare = double.PositiveInfinity;
        private const double SpeedPerShareTooMuch = 1e5;
        internal double OffTimeCost(double[] anchors)
            => double.IsPositiveInfinity(TimeShare) ? 0.0 : SpeedPerShareTooMuch * Math.Max(0.0, WorstTimeShare(anchors) - TimeShare);

        // What late game times and whole laps leave of a second.
        internal const double StayRoundsSeconds = 1e-3;

        private Vector3d Sweep(int arc) => Plan.Arcs[arc].Prograde ? normal[arc] : -normal[arc];

        /// <summary>The arc between two planets' centres as the search looks at it: one flat arc, or
        /// <see cref="SolveUnrolled"/> with what the bend between the two planes costs.</summary>
        internal bool SolveBetween(int arc, bool unrolled, in Place from, in Place to, double seconds,
            out Vector3d leaving, out Vector3d arriving, out double bendCost)
        {
            bendCost = 0.0;
            bool solved = unrolled
                ? SolveUnrolled(arc, from.Pos, to.Pos, seconds, out leaving, out arriving)
                : Solve(arc, from.Pos, to.Pos, seconds, Vector3d.zero, out leaving, out arriving, out _);
            if (unrolled && solved)
                bendCost = tilt[arc] * Math.Min(leaving.magnitude, arriving.magnitude);
            leaving -= from.Vel;
            arriving -= to.Vel;
            return solved;
        }

        internal Place PlaceOf(int piece, double ut)
        {
            Planets[piece].StateAt(ut, out Vector3d pos, out Vector3d vel);
            return new Place { Pos = pos, Vel = vel };
        }

        internal struct Place
        {
            internal Vector3d Pos, Vel;
        }

        /// <summary>What does not fit with arcs of these kinds (<see cref="SolveBetween"/>); infinity where one
        /// has no solution.</summary>
        internal double RoughCost(double[] anchors, bool[] unrolled)
        {
            Vector3d? arriving = null;
            if (!InOrder(anchors))
                return double.PositiveInfinity;
            double sum = OffTimeCost(anchors);
            for (int a = 0; a < Plan.Arcs.Count; a++)
            {
                if (Plan.Arcs[a].Stay != null)
                {
                    if (Plan.TurnAsOne(a))
                        continue;
                    sum += RoughMisfit(a, unrolled[a - 1], arriving, null);
                    arriving = null;
                    continue;
                }
                double exitUT = ExitUT(anchors, a);
                if (!SolveBetween(a, unrolled[a], PlaceOf(a, exitUT), PlaceOf(a + 1, anchors[a + 1]), anchors[a + 1] - exitUT,
                        out Vector3d leaving, out Vector3d arrives, out double bendCost))
                    return double.PositiveInfinity;
                sum += bendCost + RoughMisfit(a, unrolled[a], arriving, leaving);
                arriving = arrives;
            }
            return sum + RoughMisfit(Plan.Arcs.Count, unrolled[Plan.Arcs.Count - 1], arriving, null);
        }

        /// <summary>What a piece costs next to an arc of this kind: at the end of the flight an unrolled arc says
        /// nothing about up and down.</summary>
        internal double RoughMisfit(int piece, bool unrolled, Vector3d? arriving, Vector3d? leaving)
            => unrolled && !(arriving.HasValue && leaving.HasValue)
                ? SizeAndBendMisfit(piece, arriving, leaving) : PieceMisfit(piece, arriving, leaving);

        /// <summary>
        /// For each arc the direction it had best bend in, zero for none: the one that leaves the least over at the two
        /// pieces next to it, its own bend counted. With <paramref name="everyArcBends"/> zero is no choice where a
        /// bend can be had: for a launch whose edges do not settle (<see cref="Aim"/>). The places of <paramref name="burns"/> are moved
        /// to where they fit best too.
        /// </summary>
        internal Vector3d[] ChooseHinges(double[] anchors, bool everyArcBends = false, BurnPlace[] burns = null)
        {
            int arcs = Plan.Arcs.Count;
            var hinge = new Vector3d[arcs];
            var leaving = new Vector3d?[arcs];
            var arriving = new Vector3d?[arcs];
            for (int round = 0; round < 2; round++)
                for (int a = 0; a < arcs; a++)
                {
                    if (Plan.Arcs[a].Stay != null)
                        continue;
                    if (Plan.Arcs[a].Burn != null)
                    {
                        double leavesUT = ExitUT(anchors, a);
                        MoveTheBurn(a, PlaceOf(a, leavesUT), PlaceOf(a + 1, anchors[a + 1]), anchors[a + 1] - leavesUT, Into(a, arriving), OutOf(a + 1, leaving),
                            CloseSteps, ref burns[a], out Ends ends);
                        leaving[a] = ends.Leaving;
                        arriving[a] = ends.Arriving;
                        continue;
                    }
                    int arc = a;
                    double exitUT = ExitUT(anchors, a), seconds = anchors[a + 1] - exitUT;
                    Planets[a].StateAt(exitUT, out Vector3d r1, out Vector3d p1);
                    Planets[a + 1].StateAt(anchors[a + 1], out Vector3d r2, out Vector3d p2);
                    double least = double.PositiveInfinity;
                    Vector3d best = Vector3d.zero, axis = Sweep(a), start = r1.normalized;
                    Vector3d? bestLeaving = null, bestArriving = null;
                    bool Try(Vector3d p)
                    {
                        if (!Solve(arc, r1, r2, seconds, p, out Vector3d v1, out Vector3d v2, out BrokenPlaneTransfer.Legs legs)
                            || (p != Vector3d.zero && !BendsInTheCoast(legs.HingeSeconds, seconds)))
                            return false;
                        double cost = (legs.HingeVelOut - legs.HingeVelIn).magnitude
                            + PieceMisfit(arc, Into(arc, arriving), v1 - p1) + PieceMisfit(arc + 1, v2 - p2, OutOf(arc + 1, leaving));
                        if (!(cost < least))
                            return false;
                        least = cost;
                        best = p;
                        bestLeaving = v1 - p1;
                        bestArriving = v2 - p2;
                        return true;
                    }
                    Vector3d At(double round_, double up) => AxisTurn.About(axis, round_).Rotate(start) * Math.Cos(up * Math.PI / 180.0)
                        + axis * Math.Sin(up * Math.PI / 180.0);
                    if (!everyArcBends)
                        Try(Vector3d.zero);
                    double d = 90.0, u = 0.0;
                    for (double at = 10.0; at < 180.0; at += 20.0)
                        if (Try(At(at, 0.0)))
                            d = at;
                    for (double s = 10.0; s > 0.2; s *= 0.5)
                        for (bool nearer = true; nearer;)
                        {
                            nearer = false;
                            for (int way = 0; way < 4; way++)
                            {
                                double d2 = d + (way == 0 ? s : way == 1 ? -s : 0.0), u2 = u + (way == 2 ? 0.2 * s : way == 3 ? -0.2 * s : 0.0);
                                if (!Try(At(d2, u2)))
                                    continue;
                                d = d2;
                                u = u2;
                                nearer = true;
                            }
                        }
                    if (double.IsPositiveInfinity(least))
                        Try(Vector3d.zero);
                    hinge[a] = best;
                    leaving[a] = bestLeaving;
                    arriving[a] = bestArriving;
                }
            return hinge;
        }

        // Well between the ends.
        private static bool BendsInTheCoast(double hingeSeconds, double seconds)
        {
            double margin = BrokenPlaneTransfer.EndMarginFraction * seconds;
            return hingeSeconds > margin && hingeSeconds < seconds - margin;
        }

        /// <summary>
        /// Solves every arc for the given anchors and bends. With <paramref name="edgeToEdge"/> the arcs run between
        /// the turned recorded points on the edges, else between the centres, which is much the same speeds for a
        /// fraction of the work. Null when an arc has no solution, or the edges do not settle.
        /// </summary>
        internal TourAim Aim(double[] anchors, Vector3d[] hinges, bool edgeToEdge, double homeOffDeg = 0.0, BurnPlace[] burns = null, double endOffDeg = 0.0)
        {
            var aim = new TourAim((double[])anchors.Clone()) { Limits = Plan.Limits, Burns = (BurnPlace[])burns?.Clone() };
            int arcs = Plan.Arcs.Count;
            var leaving = new Vector3d?[arcs];
            var arriving = new Vector3d?[arcs];
            var from = new Vector3d[arcs + 1];
            var fromVel = new Vector3d[arcs + 1];
            var to = new Vector3d[arcs + 1];
            var toVel = new Vector3d[arcs + 1];
            for (int i = 0; i <= arcs; i++)
            {
                Planets[i].StateAt(anchors[i], out to[i], out toVel[i]);
                from[i] = to[i];
                fromVel[i] = toVel[i];
                if (Plan.Pieces[i].StaySeconds > 0.0)
                    Planets[i].StateAt(ExitUT(anchors, i), out from[i], out fromVel[i]);
            }
            AxisTurn asItComes = default(AxisTurn);
            bool settled = !edgeToEdge;
            for (int pass = 0; pass == 0 || !settled; pass++)
            {
                if (pass == MostEdgePasses)
                    return null;
                settled = !edgeToEdge || pass > 0;
                for (int a = 0; a < arcs; a++)
                {
                    if (Plan.Arcs[a].Stay != null)
                        continue;
                    Vector3d startWas = aim.StartPos[a], endWas = aim.EndPos[a];
                    aim.StartPos[a] = from[a];
                    aim.EndPos[a] = to[a + 1];
                    if (pass > 0)
                    {
                        if (Plan.Pieces[a].LeadOut != null)
                            Plan.Pieces[a].LeadOut.Fly(Planets[a], aim.Turn[a], ExitUT(anchors, a)).GetStateAtUT(ExitUT(anchors, a), out aim.StartPos[a], out _);
                        else
                            aim.StartPos[a] += Plan.Pieces[a].Station != null ? OffTheStation(a, anchors, true)
                                : EdgePoint(Plan.Pieces[a].ExitPos, aim.Turn[a], leaving[a].Value, 1.0, out _);
                        aim.EndPos[a] += Plan.Pieces[a + 1].Station != null ? OffTheStation(a + 1, anchors, false)
                            : a + 1 == arcs && endOffDeg != 0.0 ? aim.Turn[a + 1].Rotate(Plan.Pieces[a + 1].EntryPos)
                            : EdgePoint(Plan.Pieces[a + 1].EntryPos, aim.Turn[a + 1], arriving[a].Value, -1.0, out aim.JumpsIn[a + 1]);
                    }
                    settled &= !edgeToEdge || ((aim.StartPos[a] - startWas).magnitude < EdgeSettledMetres
                        && (aim.EndPos[a] - endWas).magnitude < EdgeSettledMetres);
                    aim.Hinge[a] = hinges[a];
                    if (Plan.Arcs[a].Burn != null)
                    {
                        if (!SolveOverTheBurn(a, aim.StartPos[a], aim.EndPos[a], anchors[a + 1] - ExitUT(anchors, a), burns[a], out aim.Bend[a]))
                            return null;
                        aim.StartVel[a] = aim.Bend[a].V1;
                        aim.EndVel[a] = aim.Bend[a].V2;
                    }
                    else if (!Solve(a, aim.StartPos[a], aim.EndPos[a], anchors[a + 1] - ExitUT(anchors, a), hinges[a],
                            out aim.StartVel[a], out aim.EndVel[a], out aim.Bend[a]))
                        return null;
                    leaving[a] = aim.StartVel[a] - fromVel[a];
                    arriving[a] = aim.EndVel[a] - toVel[a + 1];
                }
                for (int i = 0; i <= arcs; i++)
                    aim.Turn[i] = Turn(i, Into(i, arriving), OutOf(i, leaving), out aim.TurnDeg[i]);
                if (homeOffDeg != 0.0 && arcs > 0)
                    aim.Turn[0] = AxisTurn.About(Pole, aim.TurnDeg[0] += homeOffDeg);
                asItComes = aim.Turn[arcs];
                if (endOffDeg != 0.0 && arcs > 0)
                    aim.Turn[arcs] = Plan.Pieces[arcs].TurnBy(aim.TurnDeg[arcs] = Wrap180(aim.TurnDeg[arcs] + endOffDeg));
                for (int a = 0; a < arcs; a++)
                    if (Plan.Arcs[a].Stay?.Round != null)
                        TurnApart(aim, a, arriving[a - 1].Value, leaving[a + 1].Value);
            }
            if (arcs == 0 && startTurn.HasValue)
                aim.Turn[0] = startTurn.Value;
            else if (arcs == 0)
                aim.Turn[0] = AxisTurn.About(Pole, aim.TurnDeg[0] = TurnWithThePlanetDeg(anchors[0]) + homeOffDeg);
            for (int a = 0; a < arcs; a++)
            {
                if (Plan.Arcs[a].Stay != null)
                    continue;
                aim.SpeedMisfit += Plan.Arcs[a].Burn != null ? Math.Abs(BurnMisfit(a, aim.Bend[a])) : (aim.Bend[a].HingeVelOut - aim.Bend[a].HingeVelIn).magnitude;
                aim.CornerDeg = Math.Max(aim.CornerDeg, aim.Bend[a].BendDeg);
                Misfit(leaving[a].Value, Plan.Pieces[a], Plan.Pieces[a].ExitVel, aim.Turn[a], aim);
                // The corner a last piece is turned by on purpose says nothing about which launch flies.
                Misfit(arriving[a].Value, Plan.Pieces[a + 1], Plan.Pieces[a + 1].EntryVel, a + 1 == arcs ? asItComes : aim.Turn[a + 1], aim, a + 1 < arcs || endOffDeg == 0.0);
            }
            return aim;
        }

        /// <summary>Where the ship is beside the station of a piece as it leaves it, or comes.</summary>
        internal Vector3d OffTheStation(int piece, double[] anchors, bool leaves)
        {
            TourPiece p = Plan.Pieces[piece];
            return leaves ? p.Station.AsThen(p.ExitPos, p.ExitUT, ExitUT(anchors, piece))
                : p.Station.AsThen(p.EntryPos, p.EntryUT, anchors[piece]);
        }

        // The turned recorded point on the edge; where the ship would come out of the planet there (going in) or
        // go into it (going out), the point where its own path meets the sphere.
        private static Vector3d EdgePoint(Vector3d recorded, in AxisTurn turn, Vector3d velocity, double outward, out bool jumps)
        {
            Vector3d turned = turn.Rotate(recorded);
            jumps = outward * Vector3d.Dot(turned, velocity) <= 0.0;
            return jumps ? velocity * (outward * recorded.magnitude / velocity.magnitude) : turned;
        }

        /// <summary>The turn of a piece that shares what does not fit between the way in and the way out.</summary>
        internal AxisTurn Turn(int piece, Vector3d? arriving, Vector3d? leaving, out double aboutPoleDeg)
        {
            TourPiece p = Plan.Pieces[piece];
            aboutPoleDeg = double.NaN;
            if (p.Station != null)
                return AxisTurn.About(Pole, 0.0);
            if (piece == 0 && startTurn.HasValue)
                return startTurn.Value;
            aboutPoleDeg = TurnDeg(p, arriving, leaving);
            AxisTurn aboutPole = p.TurnBy(aboutPoleDeg);
            if (!p.TurnsFreely || p.AtARoundOrbit)
                return aboutPole;
            aboutPoleDeg = double.NaN;
            if (!leaving.HasValue)
                return AxisTurn.Shortest(aboutPole.Rotate(p.EntryVel), arriving.Value).After(aboutPole);
            return TryPlaneOntoPlane(p.EntryVel, p.ExitVel, arriving.Value, leaving.Value, out AxisTurn free) ? free : aboutPole;
        }

        // Turns the two pieces with a round orbit between them: the one that something has to be in place for about the pole, the
        // other from there about the axis of the orbit. With nothing to be in place the orbit is tipped too, so
        // that both ways lie in it as recorded.
        private void TurnApart(TourAim aim, int a, Vector3d arriving, Vector3d leaving)
        {
            TourPiece before = Plan.Pieces[a], after = Plan.Pieces[a + 1];
            Vector3d axis = AxisOf(Plan.Arcs[a].Stay.Round.Value);
            bool holdsAfter = after.Ties.Count > 0;
            if (before.Ties.Count == 0 && !holdsAfter)
                aim.Turn[a] = Tipped(aim.Turn[a], axis, before.EntryVel, after.ExitVel, arriving, leaving);
            AxisTurn held = aim.Turn[holdsAfter ? a + 1 : a];
            axis = held.Rotate(axis);
            double deg = DegreesAbout(axis, held.Rotate(holdsAfter ? before.EntryVel : after.ExitVel), holdsAfter ? arriving : leaving);
            aim.Turn[holdsAfter ? a : a + 1] = AxisTurn.About(axis, deg).After(held);
            aim.TurnDeg[holdsAfter ? a : a + 1] = double.NaN;
            double further = holdsAfter ? -deg : deg;
            aim.FurtherRoundDeg[a] = further < 0.0 ? further + 360.0 : further;
        }

        // The turn that brings the way in onto the one there is and the axis to where the way out is as far from it as
        // recorded, on the side nearer to where a turn about the pole alone (or as good) has it.
        private static AxisTurn Tipped(AxisTurn rough, Vector3d axis, Vector3d entry, Vector3d exit, Vector3d arriving, Vector3d leaving)
        {
            Vector3d a = arriving.normalized, b = leaving.normalized, up = Vector3d.Cross(a, b);
            double g = Vector3d.Dot(a, b), ca = Vector3d.Dot(axis, entry.normalized), cb = Vector3d.Dot(axis, exit.normalized);
            if (!(up.sqrMagnitude > 1e-6))
                return rough;
            Vector3d flat = (a * (ca - g * cb) + b * (cb - g * ca)) / up.sqrMagnitude;
            double left = 1.0 - flat.sqrMagnitude;
            Vector3d high = left > 0.0 ? up * Math.Sqrt(left / up.sqrMagnitude) : Vector3d.zero, was = rough.Rotate(axis);
            Vector3d there = (Vector3d.Dot(was, high) < 0.0 ? flat - high : flat + high).normalized;
            AxisTurn tip = AxisTurn.Shortest(rough.Rotate(entry), arriving).After(rough);
            return AxisTurn.About(a, DegreesAbout(a, tip.Rotate(axis), there)).After(tip);
        }

        internal static double DegreesAbout(Vector3d axis, Vector3d from, Vector3d to)
            => Math.Atan2(Vector3d.Dot(axis, Vector3d.Cross(from, to)), Vector3d.Dot(from, to) - Vector3d.Dot(axis, from) * Vector3d.Dot(axis, to))
                * 180.0 / Math.PI;

        private Vector3d AxisOf(OrbitSegment orbit)
        {
            BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                orbit, Bodies.Find(orbit.bodyName).Mu, out BallisticExtrapolator.TwoBodyOrbit round);
            round.GetStateAtUT(orbit.startUT, out Vector3d position, out Vector3d velocity);
            return Vector3d.Cross(position, velocity).normalized;
        }

        // A flight that only leaves its planet goes on round the root as it did when the whole of it is turned by as much as the
        // planet has gone round since.
        private double TurnWithThePlanetDeg(double anchorUT)
        {
            Planets[0].StateAt(anchorUT, out Vector3d now, out _);
            Planets[0].StateAt(Plan.Pieces[0].AnchorUT, out Vector3d recorded, out _);
            return Wrap180(BearingDeg(now) - BearingDeg(recorded));
        }

        internal static readonly Vector3d Pole = new Vector3d(0.0, 0.0, 1.0);

        // The turn that brings the plane of two speeds onto that of two others and shares what the angles between them
        // differ by. False when a pair lies on one line and so has no plane.
        private static bool TryPlaneOntoPlane(Vector3d fromIn, Vector3d fromOut, Vector3d toIn, Vector3d toOut, out AxisTurn turn)
        {
            turn = default;
            Vector3d fromNormal = Vector3d.Cross(fromIn.normalized, fromOut.normalized);
            Vector3d toNormal = Vector3d.Cross(toIn.normalized, toOut.normalized);
            if (!(fromNormal.magnitude > 1e-6 && toNormal.magnitude > 1e-6))
                return false;
            fromNormal = fromNormal.normalized;
            toNormal = toNormal.normalized;
            Vector3d along = (fromIn.normalized + fromOut.normalized).normalized;
            // Two opposite normals have no shortest turn; half a turn about a line in the plane does it.
            AxisTurn tip = Vector3d.Dot(fromNormal, toNormal) > -1.0 + 1e-9
                ? AxisTurn.Shortest(fromNormal, toNormal) : AxisTurn.About(along, 180.0);
            Vector3d tipped = tip.Rotate(along), wanted = (toIn.normalized + toOut.normalized).normalized;
            double round = Math.Atan2(Vector3d.Dot(Vector3d.Cross(tipped, wanted), toNormal), Vector3d.Dot(tipped, wanted));
            turn = AxisTurn.About(toNormal, round * 180.0 / Math.PI).After(tip);
            return true;
        }

        private static double TurnDeg(TourPiece p, Vector3d? arriving, Vector3d? leaving)
        {
            double turnIn = arriving.HasValue ? p.DegreesTo(p.EntryVel, arriving.Value) : 0.0;
            double turnOut = leaving.HasValue ? p.DegreesTo(p.ExitVel, leaving.Value) : 0.0;
            if (!leaving.HasValue)
                return Wrap180(turnIn);
            return !arriving.HasValue ? Wrap180(turnOut) : Wrap180(turnIn + 0.5 * Wrap180(turnOut - turnIn));
        }

        private static void Misfit(Vector3d solved, TourPiece piece, Vector3d recorded, in AxisTurn turn, TourAim aim, bool countsTheCorner = true)
        {
            if (piece.Station != null)
            {
                aim.SpeedMisfit += Math.Abs(solved.magnitude - recorded.magnitude);
                return;
            }
            Vector3d turned = turn.Rotate(recorded);
            aim.SpeedMisfit += (solved - turned).magnitude;
            if (countsTheCorner)
                aim.CornerDeg = Math.Max(aim.CornerDeg, KeptFirstLeg.BendDegrees(turned, solved));
        }

        /// <summary>What the piece costs in m/s with the ship coming in and going out like this; for an end
        /// piece one of the two is not given.</summary>
        internal double PieceMisfit(int piece, Vector3d? arriving, Vector3d? leaving)
        {
            TourPiece p = Plan.Pieces[piece];
            if (piece == 0 && startTurn.HasValue && leaving.HasValue && p.Station == null)
                return (leaving.Value - startTurn.Value.Rotate(p.ExitVel)).magnitude;
            if (p.TurnsFreely)
                return SizeAndBendMisfit(piece, arriving, leaving);
            double deg = TurnDeg(p, arriving, leaving), sum = 0.0;
            if (arriving.HasValue)
                sum += (arriving.Value - p.Turned(p.EntryVel, deg)).magnitude;
            if (leaving.HasValue)
                sum += (leaving.Value - p.Turned(p.ExitVel, deg)).magnitude;
            return sum;
        }

        /// <summary>The same for a piece that could be tipped as well as turned: only its bend and the speeds count.</summary>
        internal double SizeAndBendMisfit(int piece, Vector3d? arriving, Vector3d? leaving)
        {
            // It burns at the station whichever way it comes and goes.
            if (Plan.Pieces[piece].Station != null)
                return (arriving.HasValue ? Math.Abs(arriving.Value.magnitude - entrySpeed[piece]) : 0.0)
                    + (leaving.HasValue ? Math.Abs(leaving.Value.magnitude - exitSpeed[piece]) : 0.0);
            if (!leaving.HasValue)
                return arriving.HasValue ? Math.Abs(arriving.Value.magnitude - entrySpeed[piece]) : 0.0;
            if (!arriving.HasValue)
                return Plan.Pieces[piece].ComesIn ? 0.0 : Math.Abs(leaving.Value.magnitude - exitSpeed[piece]);
            double half = 0.5 * Math.Abs(KeptFirstLeg.BendDegrees(arriving.Value, leaving.Value) - bend[piece]) * Math.PI / 180.0;
            return Gap(arriving.Value.magnitude, entrySpeed[piece], half) + Gap(leaving.Value.magnitude, exitSpeed[piece], half);
        }

        /// <summary>What an arc leaves over at its two ends at the least: the difference in size.</summary>
        internal double LeastMisfit(int arc, Vector3d leaving, Vector3d arriving)
            => Math.Abs(leaving.magnitude - exitSpeed[arc]) + Math.Abs(arriving.magnitude - entrySpeed[arc + 1]);

        private static double Gap(double v, double w, double angle)
        {
            double s = 2.0 * Math.Sin(0.5 * angle);
            return Math.Sqrt((v - w) * (v - w) + v * w * s * s);
        }

        /// <summary>Sets how long the ship goes on round the low orbit before the moon, so that it comes from its recorded ground.
        /// False when no circle near the orbit takes it there; true without such an orbit.</summary>
        internal bool TryWaitInLowOrbit(TourAim aim)
        {
            if (Plan.LowOrbit == null || Plan.LowOrbit.WholeLaps)
                return true;
            double ground = 2.0 * Math.PI / Bodies.Find(Plan.LaunchGround.Value.Body).DaySeconds;
            double behind = ExactLagDeg(0, Plan.LaunchGround.Value, aim.AnchorUT[0], aim.TurnDeg[0]) * Math.PI / 180.0;
            // A launch at the very time needs none.
            bool waits = Plan.LowOrbit.TryWaitOutTurn(behind, ground, StayRoundsSeconds, out double further, out aim.LowOrbit);
            aim.LowOrbitDeg = further * 180.0 / Math.PI;
            return waits;
        }

        /// <summary>
        /// For a wait in whole laps: how many of them bring the ground nearest to where <paramref name="aim"/> needs it at the
        /// launch, or <paramref name="laps"/> where that is known, and how far it is off after them, degrees.
        /// </summary>
        internal double SiteOffDeg(TourAim aim, ref int laps)
        {
            double behind = ExactLagDeg(0, Plan.LaunchGround.Value, aim.AnchorUT[0], aim.TurnDeg[0]);
            double perLap = 360.0 * Plan.LowOrbit.LapSeconds / Bodies.Find(Plan.LaunchGround.Value.Body).DaySeconds;
            if (laps >= 0)
                return Wrap180(behind + laps * perLap);
            for (int k = 0; k <= Plan.MostLowOrbitLaps; k++)
                if (laps < 0 || Math.Abs(Wrap180(behind + k * perLap)) < Math.Abs(Wrap180(behind + laps * perLap)))
                    laps = k;
            return Wrap180(behind + laps * perLap);
        }

        /// <summary>How fast the bearing of the moon the first piece passes changes, degrees per second.</summary>
        internal static double BearingRateDeg(TourBody moon)
        {
            moon.StateAt(moon.Orbit.Epoch, out Vector3d position, out Vector3d velocity);
            return 360.0 / moon.LapSeconds * (Vector3d.Cross(position, velocity).z < 0.0 ? -1.0 : 1.0);
        }

        /// <summary>The longest such wait, 0 without one.</summary>
        internal double MostInLowOrbitSeconds => Plan.LowOrbit == null ? 0.0
            : Plan.LowOrbit.WholeLaps ? Plan.MostLowOrbitLaps * Plan.LowOrbit.LapSeconds + Plan.MostSiteShiftSeconds
            : Plan.LowOrbit.MostSeconds(2.0 * Math.PI / Bodies.Find(Plan.LaunchGround.Value.Body).DaySeconds);

        /// <summary>
        /// How far the ground or the station of a tie is from where the turned piece needs it, degrees, positive when it has not
        /// come round far enough yet.
        /// </summary>
        internal double ExactLagDeg(int piece, in TourTie tie, double anchorUT, double turnDeg)
        {
            TourBody body = Bodies.Find(tie.Body);
            double live = anchorUT + Plan.Pieces[piece].PlayedSinceAnchor(tie.RecordedUT);
            if (tie.Station != null)
                return tie.Station.LagDeg(live, turnDeg);
            return Wrap180(turnDeg - (body.GroundAngleDeg(live) - body.GroundAngleDeg(tie.RecordedUT)));
        }

        /// <summary>How far a moon is from where the turned piece passes it, as an angle seen from the planet,
        /// degrees: tilt and height count too.</summary>
        internal double MoonMissDeg(int piece, in TourTie tie, double anchorUT, double turnDeg)
        {
            if (IsAimedAt(piece, tie))
                return Math.Abs(MoonLagDeg(piece, tie, anchorUT, turnDeg));
            Vector3d recorded = MoonPlace(piece, tie.Body, tie.RecordedUT);
            Vector3d live = MoonPlace(piece, tie.Body, anchorUT + Plan.Pieces[piece].PlayedSinceAnchor(tie.RecordedUT));
            return (live - RotateZ(recorded, turnDeg)).magnitude / recorded.magnitude * 180.0 / Math.PI;
        }

        /// <summary>How far a moon is behind where the turned piece passes it, degrees round the pole.</summary>
        internal double MoonLagDeg(int piece, in TourTie tie, double anchorUT, double turnDeg)
            => IsAimedAt(piece, tie)
                ? Plan.MoonAims[piece].LagDeg(turnDeg, anchorUT + Plan.Pieces[piece].PlayedSinceAnchor(tie.RecordedUT) - tie.RecordedUT, Bodies.Find(tie.Body).LapSeconds)
                : Wrap180(turnDeg + BearingDeg(MoonPlace(piece, tie.Body, tie.RecordedUT))
                - BearingDeg(MoonPlace(piece, tie.Body, anchorUT + Plan.Pieces[piece].PlayedSinceAnchor(tie.RecordedUT))));

        /// <summary>The turn that leads to an aimed moon at that time; NaN for a moon that is not aimed at.</summary>
        internal double TurnToTheMoonDeg(int piece, in TourTie tie, double anchorUT)
            => IsAimedAt(piece, tie)
                ? Plan.MoonAims[piece].TurnFor(anchorUT + Plan.Pieces[piece].PlayedSinceAnchor(tie.RecordedUT) - tie.RecordedUT, Bodies.Find(tie.Body).LapSeconds) : double.NaN;

        // A moon that has no say in the launch is measured as one the ship is not aimed at, or the day it leaves would change.
        private bool IsAimedAt(int piece, in TourTie tie) => Plan.MoonAims[piece]?.LimitsTheLaunch == true && !tie.IsExact;

        /// <summary>True when no moon is out of reach of the burn a ship may make on its coasts to and from it.</summary>
        internal bool ReachesItsMoons(TourAim aim)
        {
            if (Plan.MoonToMoon != null && !aim.AsNearAsItComes && !Plan.MoonToMoon.CoastsOf(Plan.Pieces[0], aim).Meets(aim.TurnDeg[0]))
                return false;
            for (int i = 0; i < Plan.Pieces.Count; i++)
                if (Plan.MoonAims[i] != null && Plan.MoonAims[i].LimitsTheLaunch && !Plan.MoonAims[i].CoastsOf(Plan.Pieces[i], aim.AnchorUT[i], aim.AimedMoreAtTheMoonDeg(Plan)).Meets(aim.TurnDeg[i]))
                    return false;
            return true;
        }

        /// <summary>See <see cref="TourAim.StepsAtAMoon"/>.</summary>
        internal bool StepsAtAMoon(TourAim aim)
        {
            for (int i = 0; i < Plan.Pieces.Count; i++)
                if (Plan.MoonAims[i]?.LimitsTheLaunch == true && !Plan.MoonAims[i].CoastsOf(Plan.Pieces[i], aim.AnchorUT[i], aim.AimedMoreAtTheMoonDeg(Plan)).Reaches(aim.TurnDeg[i]))
                    return true;
            return false;
        }

        /// <summary>True when <paramref name="piece"/>, flown at <paramref name="anchorUT"/>, has the moon it is aimed at in reach, or is aimed at none.</summary>
        internal bool ReachesItsMoon(int piece, double anchorUT, double turnDeg)
            => Plan.MoonAims[piece]?.LimitsTheLaunch != true || Plan.MoonAims[piece].CoastsOf(Plan.Pieces[piece], anchorUT).Meets(turnDeg);

        /// <summary>How many times what a ship may do on its way from one moon to the other this one asks (<see cref="IMoonWindowAim.OverTheLimit"/>).</summary>
        internal double OverItsReach(TourAim aim) => Plan.MoonToMoon.CoastsOf(Plan.Pieces[0], aim).OverTheLimit(aim.TurnDeg[0]);

        // A moon's place against the piece's planet, through every level between them.
        private Vector3d MoonPlace(int piece, string moon, double ut)
        {
            Vector3d place = Vector3d.zero;
            for (TourBody b = Bodies.Find(moon); b != null && b != Planets[piece] && b.Name != Planets[piece].Name; b = Bodies.Find(b.Parent))
            {
                b.StateAt(ut, out Vector3d r, out _);
                place += r;
            }
            return place;
        }

        /// <summary>The largest miss of the moons of an aim's pieces, degrees.</summary>
        internal double WorstMoonMissDeg(int piece, double anchorUT, double turnDeg)
        {
            double worst = 0.0;
            foreach (TourTie tie in Plan.Pieces[piece].Ties)
                if (!tie.IsExact)
                    worst = Math.Max(worst, MoonMissDeg(piece, tie, anchorUT, turnDeg));
            return worst;
        }

        internal static double BearingDeg(Vector3d v) => Math.Atan2(v.y, v.x) * 180.0 / Math.PI;

        /// <summary>Turned about the pole of the stored frame, positive the way planets go round.</summary>
        internal static Vector3d RotateZ(Vector3d v, double deg)
        {
            double a = deg * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        internal static double Wrap180(double deg) => OrbitArrivalTurn.Wrap180(deg);
    }
}
