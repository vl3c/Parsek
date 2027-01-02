using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Reaim
{
    /// <summary>
    /// What one launch of a tour makes of the mission's recordings (docs/dev/plans/plan-slingshot-missions.md
    /// section 3). Near a planet a recording is drawn as it was flown, turned as a whole: its orbits here, its
    /// samples by the loop turn-back (<see cref="Clock"/>), which every scene asks. Between the planets there are
    /// only the aimed arcs, flown by the recordings of the ship's own line.
    /// </summary>
    internal sealed class TourPath : ILaunchPath
    {
        private readonly MissionTour tour;
        private readonly TourPlan plan;
        private readonly TourLaunch launch;
        // When the kept burns ended as recorded, and how the ship is turned in them.
        private readonly KeyValuePair<double, UnityEngine.Quaternion>[] burns;
        // One for each piece whose coasts are aimed at a moon.
        private readonly List<AimedCoasts> coasts = new List<AimedCoasts>();

        private struct AimedCoasts
        {
            internal IMoonWindowAim Aim;
            internal double TurnDeg, FromUT, UntilUT;
        }

        /// <summary>The launch's turns, as the body-fixed samples take them.</summary>
        public LaunchCutClock Clock { get; }

        internal TourPath(MissionTour tour, TourLaunch launch)
        {
            this.tour = tour;
            plan = tour.Plan;
            this.launch = launch;
            if (plan.WayThere != null)
            {
                TourAim there = launch.Aim;
                foreach (TourWayThere way in plan.WaysThere)
                    AddCoasts(way.Plan, there = there.WayThere.Aim);
            }
            AddCoasts(plan, launch.Aim);
            Func<string, double, double> groundAngleDeg = (name, ut) => tour.Bodies.Find(name)?.GroundAngleDeg(ut) ?? double.NaN;
            var turns = new List<LaunchSideTurn>();
            foreach (TourWayThere way in plan.WaysThere)
                if (way.Stay.OnTheGround)
                    turns.Add(LaunchSideTurn.OnTheGround(way.Stay.FromUT, way.Stay.UntilUT));
            // A ship that stands on the ground for longer than recorded goes round with it.
            foreach (TourArc link in plan.Arcs)
                if (link.Stay != null && link.Stay.OnTheGround)
                    turns.Add(LaunchSideTurn.OnTheGround(link.Stay.FromUT, link.Stay.UntilUT));
            foreach (TourLaunch.TurnedPart part in launch.Parts)
                turns.Add(LaunchSideTurn.OfPiece(part.Turn, part.FromUT, part.UntilUT, part.Planet, groundAngleDeg,
                    part.Moon, part.AtTheMoon));
            Clock = LaunchCutClock.OfTour(turns.ToArray(), name => TourPlan.PlanetOf(name, plan.Root, tour.Bodies));
            var kept = new List<KeyValuePair<double, UnityEngine.Quaternion>>();
            for (int a = 0; a < plan.Arcs.Count; a++)
                if (plan.Arcs[a].Burn is TourKeptBurn burn)
                    kept.Add(new KeyValuePair<double, UnityEngine.Quaternion>(burn.UT,
                        burn.ThrustTurn(launch.Aim.Bend[a].HingePos, launch.Aim.Bend[a].HingeVelIn, launch.Aim.Bend[a].HingeVelOut)));
            burns = kept.Count > 0 ? kept.ToArray() : null;
        }

        private void AddCoasts(TourPlan of, TourAim aim)
        {
            if (of.MoonToMoon != null)
                coasts.Add(new AimedCoasts { Aim = of.MoonToMoon.CoastsOf(of.Pieces[0], aim), TurnDeg = aim.TurnDeg[0], FromUT = of.Pieces[0].FromUT, UntilUT = of.Pieces[0].UntilUT });
            for (int i = 0; i < of.Pieces.Count; i++)
                if (of.MoonAims[i] != null)
                    coasts.Add(new AimedCoasts { Aim = of.MoonAims[i].CoastsOf(of.Pieces[i], aim.AnchorUT[i], aim.AimedMoreAtTheMoonDeg(of)), TurnDeg = aim.TurnDeg[i],
                        FromUT = of.Pieces[i].FromUT, UntilUT = of.Pieces[i].UntilUT });
        }

        /// <summary>True when it is made of the same rows of the committed list as <paramref name="other"/>. Pure.</summary>
        internal bool IsOnRowsOf(MissionTour other) => tour.Line.SequenceEqual(other.Line);

        /// <summary>True when what was recorded at <paramref name="recordedUT"/> is drawn, turned; false on the way
        /// between two planets. Pure.</summary>
        internal bool IsNearAPlanet(double recordedUT) => plan.PieceAt(recordedUT) >= 0;

        // Beside a station round the Sun nothing stands on what was recorded: the ship is on the launch's own orbits there too.
        private bool IsTurned(double recordedUT) => plan.PieceAt(recordedUT) is int at && at >= 0 && plan.Pieces[at].Station == null
            && recordedUT <= plan.Pieces[at].EdgeUT;

        internal bool TryGetTurnAt(double recordedUT, string bodyName, out TrajectoryMath.AxisTurn turn)
        {
            foreach (TourLaunch.TurnedPart part in launch.Parts)
                if (recordedUT >= part.FromUT && recordedUT <= part.UntilUT)
                {
                    turn = part.TurnOn(bodyName);
                    return true;
                }
            turn = default(TrajectoryMath.AxisTurn);
            return false;
        }

        public ILaunchPath Beside() => new TourPath(tour, launch);

        public bool FliesAnArcAt(string recordingId, double recordedUT)
            => !IsTurned(recordedUT) && recordedUT <= tour.LineUntilUT(recordingId);

        public bool IsAimedAtStation(string bodyName, double recordedUT)
            => string.Equals(bodyName, plan.Root, System.StringComparison.Ordinal) && !IsTurned(recordedUT);

        // Drawn every frame, so each is made once.
        private readonly Dictionary<int, KeyValuePair<IPlaybackTrajectory, ReaimedTrajectory>> drawn =
            new Dictionary<int, KeyValuePair<IPlaybackTrajectory, ReaimedTrajectory>>();
        private readonly Dictionary<int, KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>> orbits =
            new Dictionary<int, KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>>();

        public IPlaybackTrajectory Of(int member, IPlaybackTrajectory recorded)
        {
            if (recorded == null)
                return null;
            if (!drawn.TryGetValue(member, out KeyValuePair<IPlaybackTrajectory, ReaimedTrajectory> made)
                || !ReferenceEquals(made.Key, recorded))
                drawn[member] = made = new KeyValuePair<IPlaybackTrajectory, ReaimedTrajectory>(recorded,
                    DroppedOnAnArc(member, recorded) ?? Of(recorded, tour.LineUntilUT(member), tour.PlacesOf(member))
                        // No part in the launch: over before it begins.
                        ?? new ReaimedTrajectory(recorded, Clock, new List<OrbitSegment>(), new List<PartEvent>(),
                            recorded.StartUT, recorded.StartUT - 1.0));
            return made.Value;
        }

        public List<OrbitSegment> OrbitsOf(int member, List<OrbitSegment> recorded)
        {
            if (!orbits.TryGetValue(member, out KeyValuePair<List<OrbitSegment>, List<OrbitSegment>> made)
                || !ReferenceEquals(made.Key, recorded))
            {
                bool any = tour.TryGetWindow(member, out double from, out double until);
                double lineUntilUT = tour.LineUntilUT(member);
                if (any && DrawnTail.In(recorded) != null)
                {
                    // The launch's window is the recording's; what is drawn past its end flies the arcs too, as in Of.
                    until = Math.Max(until, recorded[recorded.Count - 1].endUT);
                    plan.Clip(lineUntilUT, ref from, ref until);
                }
                orbits[member] = made = new KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>(recorded,
                    any ? SegmentsOf(tour.IdOf(member), recorded, tour.PlacesOf(member), lineUntilUT, from, until) : new List<OrbitSegment>());
            }
            return made.Value;
        }

        /// <summary>How well the launch fits, for the log.</summary>
        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "way={0} corner={1:F1} misfit={2:F0}",
                string.Join("-", plan.Planets), launch.Aim.CornerDeg, launch.Aim.SpeedMisfit);

        /// <summary>
        /// <paramref name="recorded"/> as this launch flies it. Up to <paramref name="lineUntilUT"/>
        /// (<c>MissionTour.LineUntilUT</c>) it is the ship's own line, which flies the arcs; a ship that is left then
        /// stays at that planet. Null when it is not of the line and none of it is flown near a planet. With
        /// <paramref name="fromUT"/> only what comes after that. Pure.
        /// </summary>
        internal ReaimedTrajectory Of(IPlaybackTrajectory recorded, double lineUntilUT, TourShipPlaces places = null, double? fromUT = null)
        {
            double from = fromUT ?? recorded.StartUT, until = recorded.EndUT;
            if (!plan.Clip(lineUntilUT, ref from, ref until))
                return null;
            List<OrbitSegment> segments = SegmentsOf(recorded.RecordingId, recorded.OrbitSegments, places, lineUntilUT, from, until);
            if (GoesOn(recorded.OrbitSegments, until))
                until = Math.Max(until, recorded.EndUT);
            IPlaybackTrajectory flown = recorded;
            foreach (AimedCoasts there in coasts)
                flown = there.Aim?.TrajectoryOf(flown, there.TurnDeg) ?? flown;
            return new ReaimedTrajectory(flown, Clock, segments, EventsOf(recorded.PartEvents), from, until, burns);
        }

        // A stage has to be gone before the clock waits: the ship flies on along its arc then, and the stage would stand.
        private const double BeforeAWaitSeconds = 1e-3;

        // A stage the ship dropped between two planets, null for every other recording. It falls for as long as the ship is on
        // the same orbit: past a cut or a wait that is another one, at another recorded time. Where it goes on into the space
        // of the next planet it is drawn there as every other stage: as it was flown, turned with that part of the flight.
        private ReaimedTrajectory DroppedOnAnArc(int member, IPlaybackTrajectory stage)
        {
            double from = stage.StartUT;
            // A piece can reach past the planet's edge, up to the burn for the next one: that is on the arc too.
            if (!stage.IsDebris || stage.LoopSyncParentIdx < 0 || IsTurned(from) || !(from <= tour.LineUntilUT(stage.LoopSyncParentIdx)))
                return null;
            bool IsRoundTheRoot(OrbitSegment s) => string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal);
            List<OrbitSegment> arcs = launch.Segments.Where(s => IsRoundTheRoot(s) && from >= s.startUT && from < s.endUT).ToList(),
                way = plan.Recorded.Where(IsRoundTheRoot).OrderBy(s => Math.Max(s.startUT - from, from - s.endUT)).ToList();
            if (arcs.Count == 0 || way.Count == 0)
                return null;
            double endUT = Math.Max(arcs[0].endUT, launch.LeavesUntilUT > from ? launch.LeavesUntilUT : 0.0), until = Math.Min(stage.EndUT, endUT);
            ReaimedTrajectory there = AtTheNextPlanet(member, stage, out double arrivesUT, out double thereFromUT);
            // It may cross the edge a while after the ship.
            if (there != null && endUT >= arrivesUT - TrajectoryMath.EdgeHoleSeconds)
                until = Math.Max(until, thereFromUT);
            foreach (LoopInsert wait in launch.Timing.Inserts ?? new List<LoopInsert>())
                if (wait.AtUT >= from)
                    until = Math.Min(until, wait.AtUT - BeforeAWaitSeconds);
            List<OrbitSegment> falls = StageOnAnArc.Of(stage, way[0], arcs[0], until, tour.Bodies.Find(plan.Root));
            if (falls.Count == 0)
                return null;
            if (there != null)
                falls = TrajectoryMath.CloseEdgeHoles(falls.Concat(there.OrbitSegments).ToList());
            return new ReaimedTrajectory(there?.Inner ?? stage, Clock, falls, EventsOf(stage.PartEvents), from,
                there?.EndUT ?? falls[falls.Count - 1].endUT);
        }

        // What a stage dropped on the way to a planet is drawn on there, from "thereFromUT" on, null when nothing of it was
        // recorded or predicted there. The ship arrives at "arrivesUT".
        private ReaimedTrajectory AtTheNextPlanet(int member, IPlaybackTrajectory stage, out double arrivesUT, out double thereFromUT)
        {
            arrivesUT = thereFromUT = double.NaN;
            int next = 0;
            while (next < plan.Pieces.Count && !(plan.FromUT(next) > stage.StartUT))
                next++;
            if (next == plan.Pieces.Count || !(plan.FromUT(next) < stage.EndUT))
                return null;
            arrivesUT = plan.FromUT(next);
            ReaimedTrajectory there = Of(stage, tour.LineUntilUT(member), tour.PlacesOf(member), arrivesUT);
            if (there == null)
                return null;
            double begins = there.OrbitSegments.Count > 0 ? there.OrbitSegments[0].startUT : double.PositiveInfinity;
            foreach (TrackSection s in stage.TrackSections ?? new List<TrackSection>())
            {
                List<TrajectoryPoint> places = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames;
                if (s.endUT > arrivesUT && s.startUT < there.EndUT && places != null && places.Count > 0
                    && !string.Equals(places[places.Count - 1].bodyName, plan.Root, StringComparison.Ordinal))
                    begins = Math.Min(begins, Math.Max(arrivesUT, s.startUT));
            }
            thereFromUT = begins;
            return double.IsInfinity(begins) ? null : there;
        }

        private List<OrbitSegment> SegmentsOf(string recordingId, List<OrbitSegment> recorded, TourShipPlaces places, double lineUntilUT, double from, double until)
        {
            var segments = new List<OrbitSegment>();
            foreach (OrbitSegment s in recorded ?? new List<OrbitSegment>())
                foreach (TourLaunch.TurnedPart part in launch.Parts)
                    if (!string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal))
                        Add(segments, part.TurnOn(s.bodyName).Turn(s), Math.Max(from, part.FromUT), Math.Min(until, part.UntilUT));
            if (lineUntilUT > from)
                foreach (OrbitSegment s in launch.Segments)
                    if (string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal))
                        Add(segments, s, from, until);
            if (!(lineUntilUT >= until))
                launch.AddBesideStations(plan, recorded, places, Math.Max(from, lineUntilUT), until, segments);
            segments.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            foreach (AimedCoasts aimed in coasts)
            {
                if (aimed.Aim == null)
                    continue;
                // Only what is flown near the planet: the arcs round the root are aimed already.
                bool IsThere(OrbitSegment s) => s.startUT >= aimed.FromUT && s.startUT < aimed.UntilUT
                    && !string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal);
                List<OrbitSegment> there = segments.FindAll(IsThere);
                segments.RemoveAll(IsThere);
                segments.AddRange(aimed.Aim.PutInto(there, recordingId, aimed.TurnDeg));
                segments.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            }
            FlyOn(recordingId, recorded, until, segments);
            if (tour.StaysBehind(recordingId) is TourParting.Drift drift)
                TourParting.StayBehind(plan, launch.Segments, drift, lineUntilUT, segments);
            // An arc and what was flown near a planet meet within a physics frame, which is on neither of them: the ship would be
            // drawn on the recorded path for that long.
            return TrajectoryMath.CloseEdgeHoles(TrajectoryMath.BeginAtTheCut(segments, from));
        }

        // A ship is drawn on where the launch has no way for it: past the end of what was recorded, along its predicted orbits,
        // and one that was left when the ship of the tour went on. It stays on the orbit it is on there. Where the predicted
        // orbits lead out of the space of a planet they go round the root as it stood then: this launch leaves the planet at
        // another time and turned, so its own orbit is worked out from there. What they meet after that is not met by this launch.
        private void FlyOn(string recordingId, List<OrbitSegment> recorded, double until, List<OrbitSegment> segments)
        {
            if (segments.Count == 0 || recorded == null || recorded.Count == 0)
                return;
            double untilUT = recorded[recorded.Count - 1].endUT;
            int leaves = recorded.FindIndex(s => s.isPredicted && string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal));
            int at = leaves > 0 ? segments.FindLastIndex(s => s.startUT < recorded[leaves].startUT) : -1;
            OrbitSegment round = default(OrbitSegment);
            bool goesOut = at >= 0 && string.Equals(recorded[leaves - 1].bodyName, segments[at].bodyName, StringComparison.Ordinal)
                && launch.TryFlyOut(plan, tour.Bodies, segments[at], recorded[leaves].startUT, untilUT, out round);
            if (goesOut)
                segments.RemoveRange(at + 1, segments.Count - at - 1);
            OrbitSegment last = segments[segments.Count - 1];
            if (!(untilUT > last.endUT) || !(recorded[recorded.Count - 1].isPredicted || GoesOn(recorded, until)))
                return;
            last.endUT = goesOut ? recorded[leaves].startUT : untilUT;
            segments[segments.Count - 1] = last;
            if (goesOut)
                segments.Add(round);
            ParsekLog.VerboseOnChange("Tour", "flies-on-" + recordingId, launch.LaunchUT.ToString("F1", CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture, "drawn on after its last recorded orbit: recording={0} launch={1:F1} body={2} to={3:F1} roundTheRoot={4}",
                    recordingId, launch.LaunchUT, last.bodyName, untilUT, goesOut ? round.startUT.ToString("F1", CultureInfo.InvariantCulture) : "no"));
        }

        private static bool GoesOn(List<OrbitSegment> recorded, double until)
            => recorded != null && recorded.Count > 0 && (DrawnTail.In(recorded) != null || recorded[recorded.Count - 1].endUT > until);

        private static void Add(List<OrbitSegment> to, OrbitSegment s, double from, double until)
        {
            s.startUT = Math.Max(s.startUT, from);
            s.endUT = Math.Min(s.endUT, until);
            if (s.endUT > s.startUT)
                to.Add(s);
        }

        /// <summary>
        /// The recorded events without the burns of the arcs, but for a big one that every launch makes
        /// (<see cref="TourKeptBurn"/>): the rest of an arc is a coast, so nothing lights or is throttled on it. What goes out
        /// or comes off there still does. A burn begun on an arc and still on at the next planet's edge is lit there. Pure.
        /// </summary>
        internal List<PartEvent> EventsOf(IReadOnlyList<PartEvent> recorded)
        {
            var events = new List<PartEvent>();
            var held = new List<PartEvent>();
            if (recorded == null)
                return events;
            foreach (PartEvent e in recorded)
            {
                TourKeptBurn burn = plan.BurnAt(e.ut);
                bool near = burn != null || IsNearAPlanet(e.ut);
                if (near && held.Count > 0)
                {
                    double edgeUT = burn != null ? burn.FromUT : plan.ArrivesUT(plan.PieceAt(e.ut));
                    foreach (PartEvent h in held)
                    {
                        PartEvent lit = h;
                        lit.ut = edgeUT;
                        events.Add(lit);
                    }
                    held.Clear();
                }
                if (near)
                {
                    events.Add(e);
                    continue;
                }
                bool engineOn = e.eventType == PartEventType.EngineIgnited || e.eventType == PartEventType.EngineThrottle;
                bool rcsOn = e.eventType == PartEventType.RCSActivated || e.eventType == PartEventType.RCSThrottle;
                // Throttled to nothing is out: the recorder writes a shutdown only for an engine switched off.
                if ((engineOn || rcsOn) && e.value > 0f)
                {
                    held.Add(e);
                    continue;
                }
                bool rcs = rcsOn || e.eventType == PartEventType.RCSStopped;
                if (rcs || engineOn || e.eventType == PartEventType.EngineShutdown)
                    held.RemoveAll(h => h.partPersistentId == e.partPersistentId && h.moduleIndex == e.moduleIndex
                        && rcs == (h.eventType == PartEventType.RCSActivated || h.eventType == PartEventType.RCSThrottle));
                events.Add(e);
            }
            return events;
        }
    }
}
