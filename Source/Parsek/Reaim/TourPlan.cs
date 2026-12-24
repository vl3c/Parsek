using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>Something that has to stand under or beside the ship as it did when a piece was flown.</summary>
    internal struct TourTie
    {
        /// <summary>True: the ground of <see cref="Body"/>, which is met exactly. False: the place of the moon
        /// <see cref="Body"/> on its orbit round the piece's planet, whose miss is counted.</summary>
        internal bool Ground;
        internal string Body;
        /// <summary>The recorded instant it is read at.</summary>
        internal double RecordedUT;
    }

    /// <summary>Everything flown near one child of the common parent, its moons included.</summary>
    internal sealed class TourPiece
    {
        internal string Planet;
        /// <summary>The recorded times at the edge; NaN where the flight starts or ends in the piece.</summary>
        internal double EntryUT = double.NaN, ExitUT = double.NaN;
        /// <summary>The recorded state against the planet at the edge.</summary>
        internal Vector3d EntryPos, EntryVel, ExitPos, ExitVel;
        internal readonly List<TourTie> Ties = new List<TourTie>();
        /// <summary>The whole laps a launch leaves out of the piece, in recorded order.</summary>
        internal readonly List<GhostPlaybackLogic.LoopCut> Cuts = new List<GhostPlaybackLogic.LoopCut>();

        internal bool HasEntry => !double.IsNaN(EntryUT);
        internal bool HasExit => !double.IsNaN(ExitUT);

        /// <summary>A pass that touches no ground and no moon: nothing holds it to its planet's pole, so it may be
        /// tipped as well as turned. The ends of a flight are not, their orbits keep their tilt.</summary>
        internal bool TurnsFreely => HasEntry && HasExit && Ties.Count == 0;

        /// <summary>The recorded time a launch is counted from in this piece: the entry, the exit of a first piece.</summary>
        internal double AnchorUT => HasEntry ? EntryUT : ExitUT;

        /// <summary>How long after the anchor the recorded instant <paramref name="recordedUT"/> is played.</summary>
        internal double PlayedSinceAnchor(double recordedUT)
            => GhostPlaybackLogic.CompressSpanUT(recordedUT, Cuts) - GhostPlaybackLogic.CompressSpanUT(AnchorUT, Cuts);

        /// <summary>How long the ship stays, 0 in the first and the last piece.</summary>
        internal double StaySeconds => HasEntry && HasExit ? PlayedSinceAnchor(ExitUT) : 0.0;
    }

    /// <summary>What was flown round the common parent between two pieces.</summary>
    internal struct TourArc
    {
        internal double StartUT, EndUT;
        /// <summary>How long it took less the whole turns in it: where the search looks first.</summary>
        internal double PartTurnSeconds;
        /// <summary>The middle of the longest stretch coasted on one orbit: where a launch's cut or wait goes.</summary>
        internal double CoastMiddleUT;
        /// <summary>The way round.</summary>
        internal bool Prograde;

        internal double Seconds => EndUT - StartUT;
    }

    /// <summary>
    /// A recorded flight as pieces near planets and the arcs between them (docs/dev/plans/plan-slingshot-missions.md
    /// section 1). Every launch keeps the pieces, each turned as a whole about its planet's pole, and aims the
    /// arcs anew.
    /// </summary>
    internal sealed class TourPlan
    {
        internal const string ReasonNoOrbits = "no-orbits";
        internal const string ReasonNoCommonParent = "no-common-parent";
        internal const string ReasonNeverLeft = "never-left-its-planet";
        internal const string ReasonStartsRoundTheSun = "starts-round-the-sun";
        internal const string ReasonEdge = "edge-state";
        internal const string ReasonBody = "body";
        internal const string ReasonTwoGrounds = "two-grounds-in-one-piece";
        internal const string ReasonStillGround = "ground-that-does-not-turn";

        /// <summary>A recorded place this many sphere radii from the planet is still its edge.</summary>
        private const double EdgeSlack = 0.25;

        /// <summary>The recorded span a launch plays, and the ship's orbits in it.</summary>
        internal double StartUT { get; private set; }
        internal double EndUT { get; private set; }
        internal IReadOnlyList<OrbitSegment> Recorded { get; private set; }

        /// <summary>The common parent of the planets (the Sun).</summary>
        internal string Root { get; private set; }
        internal double RootMu { get; private set; }
        internal IReadOnlyList<TourPiece> Pieces { get; private set; }
        /// <summary>One between each two pieces.</summary>
        internal IReadOnlyList<TourArc> Arcs { get; private set; }
        /// <summary>The recorded orbits round the root after the last piece, one per orbit flown; empty for a
        /// flight that ends in a piece.</summary>
        internal IReadOnlyList<OrbitSegment> FreeEnd { get; private set; }
        /// <summary>True for a flight from one planet to another and no further, whatever moons it passes there.</summary>
        internal bool IsDirect { get; private set; }
        /// <summary>True when the flight passes a planet or a moon between its start and its end: only such a
        /// flight has to fit.</summary>
        internal bool PassesOthers { get; private set; }

        /// <summary>
        /// Reads the plan from a ship's recorded orbits, as much of them as lies in the span a launch plays: a lap may
        /// only be left out where it is played at all. <paramref name="groundTouches"/> are recorded instants at
        /// which the ship stood on or flew just over the ground of the named body; there and in
        /// <paramref name="moonsMetByOthers"/> are those of the ships that came with it too, which every launch turns
        /// and times with it. Null with the reason when the flight has no such shape. Pure.
        /// </summary>
        internal static TourPlan Read(
            IReadOnlyList<OrbitSegment> recorded, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers = null)
        {
            var segments = new List<OrbitSegment>();
            for (int i = 0; recorded != null && i < recorded.Count; i++)
            {
                OrbitSegment s = recorded[i];
                s.startUT = Math.Max(s.startUT, spanStartUT);
                s.endUT = Math.Min(s.endUT, spanEndUT);
                if (!s.isPredicted && !string.IsNullOrEmpty(s.bodyName) && s.endUT > s.startUT)
                    segments.Add(s);
            }
            segments.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            if (segments.Count == 0)
                return Refuse(ReasonNoOrbits, out reason);

            string root = CommonParent(segments, bodies);
            if (root == null)
                return Refuse(ReasonNoCommonParent, out reason);
            var plan = new TourPlan
            {
                Root = root, RootMu = bodies.Find(root).Mu, StartUT = spanStartUT, EndUT = spanEndUT, Recorded = segments,
            };
            if (segments[0].bodyName == root)
                return Refuse(ReasonStartsRoundTheSun, out reason);

            var pieces = new List<TourPiece>();
            var arcs = new List<TourArc>();
            plan.FreeEnd = new List<OrbitSegment>();
            int at = 0;
            while (at < segments.Count)
            {
                int end = at;
                string planet = PlanetOf(segments[at].bodyName, root, bodies);
                while (end < segments.Count && PlanetOf(segments[end].bodyName, root, bodies) == planet)
                    end++;
                List<OrbitSegment> run = segments.GetRange(at, end - at);
                if (planet == null && end == segments.Count)
                {
                    plan.FreeEnd = OneOrbitEach(run);
                }
                else if (planet == null)
                {
                    arcs.Add(ReadArc(run, segments[end].startUT, plan.RootMu));
                }
                else
                {
                    var piece = new TourPiece { Planet = planet };
                    if (at > 0)
                    {
                        piece.EntryUT = run[0].startUT;
                        if (!TryEdge(run[0], planet, piece.EntryUT, bodies, out piece.EntryPos, out piece.EntryVel))
                            return Refuse(ReasonEdge, out reason);
                    }
                    if (end < segments.Count)
                    {
                        piece.ExitUT = segments[end].startUT;
                        if (!TryEdge(run[run.Count - 1], planet, piece.ExitUT, bodies, out piece.ExitPos, out piece.ExitVel))
                            return Refuse(ReasonEdge, out reason);
                    }
                    pieces.Add(piece);
                    reason = ReadTiesAndCuts(piece, run, groundTouches, moonsMetByOthers, bodies);
                    if (reason != null)
                        return null;
                }
                at = end;
            }
            if (!pieces[0].HasExit)
                return Refuse(ReasonNeverLeft, out reason);
            plan.Pieces = pieces;
            plan.Arcs = arcs;
            plan.IsDirect = pieces.Count == 2 && plan.FreeEnd.Count == 0;
            plan.PassesOthers = !plan.IsDirect || PassesAMoon(segments, pieces, bodies);
            reason = null;
            return plan;
        }

        /// <summary>The recorded times piece <paramref name="piece"/> is flown between. A recorded time before the span
        /// belongs to the first piece, one after it to the last: a dropped stage may outlast the flight.</summary>
        internal double FromUT(int piece) => Pieces[piece].HasEntry ? Pieces[piece].EntryUT : double.NegativeInfinity;

        internal double UntilUT(int piece) => Pieces[piece].HasExit ? Pieces[piece].ExitUT : double.PositiveInfinity;

        /// <summary>The piece flown at <paramref name="recordedUT"/>, -1 on the way between two planets. Pure.</summary>
        internal int PieceAt(double recordedUT)
        {
            for (int i = 0; i < Pieces.Count; i++)
                if (recordedUT >= FromUT(i) && recordedUT <= UntilUT(i))
                    return i;
            return -1;
        }

        /// <summary>
        /// Leaves of the recorded time <paramref name="from"/> to <paramref name="until"/> what a launch draws of a
        /// recording that is the ship's own up to <paramref name="lineUntilUT"/>. Only the ship flies the arcs; one it left
        /// stays at that planet, and a stage or a lander at the one it was recorded at first. False when that is nothing.
        /// Pure.
        /// </summary>
        internal bool Clip(double lineUntilUT, ref double from, ref double until)
        {
            if (lineUntilUT > from)
            {
                if (lineUntilUT < until)
                    until = PieceAt(lineUntilUT) >= 0 ? Math.Min(until, UntilUT(PieceAt(lineUntilUT))) : lineUntilUT;
                return true;
            }
            for (int i = 0; i < Pieces.Count; i++)
            {
                double start = Math.Max(from, FromUT(i)), end = Math.Min(until, UntilUT(i));
                if (end <= start)
                    continue;
                from = start;
                until = end;
                return true;
            }
            return false;
        }

        private static TourPlan Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        // The body every other one of the flight goes round, however many levels down.
        private static string CommonParent(List<OrbitSegment> segments, ITourBodies bodies)
        {
            foreach (OrbitSegment candidate in segments)
            {
                bool all = true;
                foreach (OrbitSegment s in segments)
                    all = all && (s.bodyName == candidate.bodyName || PlanetOf(s.bodyName, candidate.bodyName, bodies) != null);
                if (all)
                    return candidate.bodyName;
            }
            return null;
        }

        /// <summary>The child of <paramref name="root"/> that <paramref name="body"/> is, or goes round; null for the
        /// root itself and for a body elsewhere.</summary>
        internal static string PlanetOf(string body, string root, ITourBodies bodies)
        {
            for (int guard = 0; guard < 16; guard++)
            {
                TourBody b = bodies.Find(body);
                if (b?.Parent == null)
                    return null;
                if (b.Parent == root)
                    return body;
                body = b.Parent;
            }
            return null;
        }

        private static List<OrbitSegment> OneOrbitEach(List<OrbitSegment> run)
        {
            var orbits = new List<OrbitSegment>();
            foreach (OrbitSegment s in run)
            {
                if (orbits.Count == 0
                    || !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(orbits[orbits.Count - 1], s))
                {
                    orbits.Add(s);
                    continue;
                }
                OrbitSegment longer = orbits[orbits.Count - 1];
                longer.endUT = s.endUT;
                orbits[orbits.Count - 1] = longer;
            }
            return orbits;
        }

        private static TourArc ReadArc(List<OrbitSegment> run, double endUT, double mu)
        {
            var arc = new TourArc { StartUT = run[0].startUT, EndUT = endUT, Prograde = true };
            List<OrbitSegment> orbits = OneOrbitEach(run);
            double turns = 0.0, longest = 0.0, lap = 0.0;
            for (int i = 0; i < orbits.Count; i++)
            {
                OrbitSegment o = orbits[i];
                double seconds = (i + 1 < orbits.Count ? orbits[i + 1].startUT : endUT) - o.startUT;
                double period = ReaimLoiterCompressor.OrbitalPeriod(o.semiMajorAxis, mu);
                if (!double.IsNaN(period) && o.eccentricity < 1.0)
                    turns += seconds / period;
                if (!(seconds > longest))
                    continue;
                longest = seconds;
                lap = double.IsNaN(period) ? 0.0 : period;
                arc.CoastMiddleUT = o.startUT + 0.5 * seconds;
                arc.Prograde = o.inclination <= 90.0;
            }
            arc.PartTurnSeconds = arc.Seconds - Math.Floor(turns) * lap;
            // Laps on orbits of very different lengths: the count of one does not fit the other.
            if (!(arc.PartTurnSeconds > 0.1 * lap))
                arc.PartTurnSeconds = Math.Min(arc.Seconds, lap > 0.0 ? 0.5 * lap : arc.Seconds);
            return arc;
        }

        private static bool TryEdge(OrbitSegment segment, string planet, double ut, ITourBodies bodies,
            out Vector3d position, out Vector3d velocity)
        {
            position = velocity = Vector3d.zero;
            TourBody body = bodies.Find(planet);
            if (segment.bodyName != planet
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, body.Mu, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(ut, out position, out velocity);
            double ratio = position.magnitude / body.SoiRadius;
            return Math.Abs(ratio - 1.0) <= EdgeSlack && velocity.sqrMagnitude > 0.0;
        }

        private static string ReadTiesAndCuts(TourPiece piece, List<OrbitSegment> run,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, ITourBodies bodies)
        {
            double from = piece.HasEntry ? piece.EntryUT : double.NegativeInfinity;
            double until = piece.HasExit ? piece.ExitUT : double.PositiveInfinity;
            string ground = null;
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
            {
                double ut = groundTouches[i].Value;
                TourBody body = bodies.Find(groundTouches[i].Key);
                if (!(ut >= from && ut <= until) || body == null)
                    continue;
                if (ground != null && ground != body.Name)
                    return ReasonTwoGrounds;
                if (!(Math.Abs(body.DaySeconds) > 0.0))
                    return ReasonStillGround;
                ground = body.Name;
                piece.Ties.Add(new TourTie { Ground = true, Body = body.Name, RecordedUT = ut });
            }
            for (int i = 0; i < run.Count; i++)
                if (run[i].bodyName != piece.Planet && (i == 0 || run[i - 1].bodyName != run[i].bodyName))
                    piece.Ties.Add(new TourTie { Body = run[i].bodyName, RecordedUT = run[i].startUT });
            for (int i = 0; moonsMetByOthers != null && i < moonsMetByOthers.Count; i++)
                if (moonsMetByOthers[i].Value >= from && moonsMetByOthers[i].Value <= until)
                    piece.Ties.Add(new TourTie { Body = moonsMetByOthers[i].Key, RecordedUT = moonsMetByOthers[i].Value });
            piece.Ties.Sort((a, b) => a.RecordedUT.CompareTo(b.RecordedUT));

            foreach (GhostPlaybackLogic.LoopCut cut in ReaimLoiterCompressor.ComputeCuts(run, n => bodies.Find(n)?.Mu ?? double.NaN))
                if (MayCut(piece, run, cut))
                    piece.Cuts.Add(cut);
            return null;
        }

        // A lap may go where nothing that has to be in place comes both before and after it. Laps round a moon
        // carry the ship along with it, so the way back from that moon counts as such a thing too.
        private static bool MayCut(TourPiece piece, List<OrbitSegment> run, GhostPlaybackLogic.LoopCut cut)
        {
            bool before = false, after = false;
            foreach (TourTie tie in piece.Ties)
            {
                // Another ship lands, or comes to a moon, while this one goes round.
                if (tie.RecordedUT > cut.StartUT && tie.RecordedUT < cut.StartUT + cut.LengthSeconds)
                    return false;
                before |= tie.RecordedUT <= cut.StartUT;
                after |= tie.RecordedUT > cut.StartUT;
            }
            if (before && after)
                return false;
            string body = null;
            bool leavesMoon = false;
            foreach (OrbitSegment s in run)
            {
                if (s.startUT <= cut.StartUT)
                    body = s.bodyName;
                else
                    leavesMoon |= s.bodyName != body;
            }
            return body == piece.Planet || !(leavesMoon || piece.HasExit);
        }

        private static bool PassesAMoon(List<OrbitSegment> segments, List<TourPiece> pieces, ITourBodies bodies)
        {
            string first = segments[0].bodyName, last = segments[segments.Count - 1].bodyName;
            foreach (OrbitSegment s in segments)
                if (s.bodyName != first && s.bodyName != last && bodies.Find(s.bodyName)?.Parent != null
                    && !GoesRound(first, s.bodyName, bodies) && !GoesRound(last, s.bodyName, bodies))
                    return true;
            return false;
        }

        private static bool GoesRound(string body, string other, ITourBodies bodies)
        {
            for (int guard = 0; body != null && guard < 16; guard++)
            {
                body = bodies.Find(body)?.Parent;
                if (body == other)
                    return true;
            }
            return false;
        }
    }
}
