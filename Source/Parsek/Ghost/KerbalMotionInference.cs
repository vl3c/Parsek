using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the inference has to know about the body the kerbal is on.</summary>
    internal struct KerbalBodyFacts
    {
        public double radius;
        /// <summary>Surface gravity in g.</summary>
        public double gee;
        public bool ocean;
        public bool atmosphere;
        /// <summary>Kelvin, stock's <c>bodyTemperature</c>: decides between golf and the frozen banana.</summary>
        public double temperature;

        internal static KerbalBodyFacts Kerbin
            => new KerbalBodyFacts { radius = 600000.0, gee = 1.0, ocean = true, atmosphere = true, temperature = 288.0 };
    }

    /// <summary>
    /// Works out what an EVA kerbal did in a recording that has no motion changes, one made before they
    /// were recorded: from how fast he moved, whether he was on the ground, and the flags, experiments,
    /// falls and parachute the recording does hold. Pure; the recording is never written. A ladder leaves
    /// no trace in such a recording, so holding still in the air without a jetpack is read as one.
    /// Design: docs/parsek-flight-recorder-design.md 4.16.
    /// </summary>
    internal static class KerbalMotionInference
    {
        // Between stock's standing (0), walking (0.8 m/s, less in low gravity), skipping (0.9) and running (2.2).
        internal const double StandSpeed = 0.15;
        internal const double WalkSpeed = 1.5;
        /// <summary>Stock's <c>minWalkingGee</c> and <c>minRunningGee</c>.</summary>
        internal const double SkipOnlyGee = 0.17;
        internal const double RunGee = 0.6;
        /// <summary>Climbing is 0.6 m/s; slower than this up or down is hanging on.</summary>
        internal const double ClimbSpeed = 0.15;
        internal const double LadderMaxSpeed = 1.0;
        /// <summary>A stretch shorter than this is a wobble between two samples, not a motion.</summary>
        internal const double ShortSpanSeconds = 0.25;
        /// <summary>The longest leap taken for one step of a low gravity skip.</summary>
        internal const double LongestSkipSeconds = 4.0;
        private const double HopSeconds = 0.4;
        private const double JumpSeconds = 0.3;
        private const double LandSeconds = 0.4;
        /// <summary>Deeper than this under a splashed kerbal there is no ground to stand on.</summary>
        private const double WadingMeters = 1.5;

        /// <summary>Lengths of stock's one-shot clips, for motions known by their end: the flag's name is
        /// asked once it stands, an experiment's data comes when its animation is over.</summary>
        internal const double PlantFlagSeconds = 7.458;
        internal const double GolfSeconds = 13.98;
        internal const double BananaSeconds = 9.32;
        internal const double WingnutSeconds = 4.5;
        internal const double GetUpSeconds = 2.458;
        internal const double SwimUpSeconds = 1.958;
        /// <summary>Stock's EVA situations: the banana shatters only on an airless body colder than this.</summary>
        internal const double BananaMaxKelvin = 170.0;

        private enum Ground { Air, Land, Water }

        /// <summary>One stretch between two samples.</summary>
        private struct Step
        {
            public double startUT, endUT;
            public double speed, horizontal, vertical;
            public Ground ground;
            /// <summary>Metres beside another ship: the speed is relative to it, with no up or down.</summary>
            public bool besideShip;
            /// <summary>In open space, where nothing falls.</summary>
            public bool space;
        }

        /// <summary>
        /// The timeline of the kerbal part <paramref name="pid"/>. <paramref name="recorded"/> brings its
        /// jetpack edges; <paramref name="evaScienceModule"/> is the index of the kerbal's EVA experiment
        /// among his modules, -1 when unknown.
        /// </summary>
        internal static KerbalMotionTimeline Build(
            KerbalMotionTimeline recorded, List<TrajectoryPoint> points, List<TrackSection> sections,
            List<PartEvent> events, List<FlagEvent> flags, uint pid, int evaScienceModule, KerbalBodyFacts body)
        {
            var timeline = new KerbalMotionTimeline { Inferred = true, Gee = body.gee };
            if (recorded != null)
                timeline.JetpackEdges.AddRange(recorded.JetpackEdges);

            List<Step> steps = Steps(points, sections, body);
            List<KerbalMotionSpan> spans = Motions(steps, timeline, body);
            Overlay(spans, steps, events, flags, pid, evaScienceModule, body);
            for (int i = 0; i < spans.Count; i++)
                timeline.Add(spans[i].startUT, spans[i].motion, spans[i].phaseUT);
            return timeline;
        }

        private static List<Step> Steps(List<TrajectoryPoint> points, List<TrackSection> sections, KerbalBodyFacts body)
        {
            var steps = new List<Step>();
            bool any = false;
            for (int s = 0; sections != null && s < sections.Count; s++)
            {
                TrackSection section = sections[s];
                bool relative = section.referenceFrame == ReferenceFrame.Relative;
                // The body-fixed copy of a relative stretch says up from sideways; the offsets do not.
                bool bodyFixed = relative && section.bodyFixedFrames != null && section.bodyFixedFrames.Count > 1
                    && IsSurface(section.environment);
                List<TrajectoryPoint> frames = bodyFixed ? section.bodyFixedFrames : section.frames;
                if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint || frames == null || frames.Count < 2)
                {
                    if (section.endUT > section.startUT)
                        steps.Add(new Step
                        {
                            startUT = section.startUT,
                            endUT = section.endUT,
                            ground = IsSurface(section.environment) ? Ground.Land : Ground.Air,
                            space = !IsSurface(section.environment),
                        });
                    continue;
                }
                any = true;
                AddSteps(steps, frames, section.environment, true, relative && !bodyFixed, body);
            }
            if (!any && points != null && points.Count > 1)
            {
                steps.Clear();
                AddSteps(steps, points, SegmentEnvironment.Atmospheric, false, false, body);
            }
            steps.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            return steps;
        }

        private static bool IsSurface(SegmentEnvironment environment)
            => environment == SegmentEnvironment.SurfaceMobile || environment == SegmentEnvironment.SurfaceStationary;

        private static void AddSteps(
            List<Step> steps, List<TrajectoryPoint> frames, SegmentEnvironment environment, bool environmentKnown,
            bool besideShip, KerbalBodyFacts body)
        {
            for (int i = 1; i < frames.Count; i++)
            {
                TrajectoryPoint a = frames[i - 1], b = frames[i];
                double seconds = b.ut - a.ut;
                if (!(seconds > 1e-3)) continue;
                var step = new Step
                {
                    startUT = a.ut,
                    endUT = b.ut,
                    besideShip = besideShip,
                    space = environment == SegmentEnvironment.ExoBallistic || environment == SegmentEnvironment.ExoPropulsive,
                };
                if (besideShip)
                {
                    double x = b.latitude - a.latitude, y = b.longitude - a.longitude, z = b.altitude - a.altitude;
                    step.speed = step.horizontal = Math.Sqrt(x * x + y * y + z * z) / seconds;
                    step.ground = IsSurface(environment) ? Ground.Land : Ground.Air;
                }
                else
                {
                    const double rad = Math.PI / 180.0;
                    double turn = b.longitude - a.longitude;
                    turn -= Math.Round(turn / 360.0) * 360.0;
                    double north = (b.latitude - a.latitude) * rad * (body.radius + a.altitude);
                    double east = turn * rad * Math.Cos(a.latitude * rad) * (body.radius + a.altitude);
                    step.horizontal = Math.Sqrt(north * north + east * east) / seconds;
                    step.vertical = (b.altitude - a.altitude) / seconds;
                    step.speed = Math.Sqrt(step.horizontal * step.horizontal + step.vertical * step.vertical);
                    double clearance = b.recordedGroundClearance;
                    bool down = environmentKnown ? IsSurface(environment) : clearance < 1.0;
                    step.ground = !down ? Ground.Air
                        : body.ocean && b.altitude < 1.0 && !(clearance <= WadingMeters) ? Ground.Water : Ground.Land;
                }
                steps.Add(step);
            }
        }

        private static List<KerbalMotionSpan> Motions(List<Step> steps, KerbalMotionTimeline timeline, KerbalBodyFacts body)
        {
            var spans = new List<KerbalMotionSpan>();
            for (int i = 0; i < steps.Count;)
            {
                if (steps[i].ground != Ground.Air)
                {
                    Push(spans, steps[i].startUT, Grounded(steps[i], body));
                    i++;
                    continue;
                }
                int end = i;
                while (end < steps.Count && steps[end].ground == Ground.Air) end++;
                AddAirborne(spans, steps, i, end, timeline, body);
                i = end;
            }
            DropShort(spans);
            return spans;
        }

        private static EvaMotion Grounded(Step step, KerbalBodyFacts body)
        {
            if (step.ground == Ground.Water)
                return step.horizontal < StandSpeed ? EvaMotion.SwimIdle : EvaMotion.SwimForward;
            if (step.horizontal < StandSpeed) return EvaMotion.Idle;
            if (body.gee <= SkipOnlyGee) return EvaMotion.Bound;
            if (step.horizontal < WalkSpeed) return EvaMotion.WalkForward;
            return body.gee < RunGee ? EvaMotion.Bound : EvaMotion.Run;
        }

        private static void AddAirborne(
            List<KerbalMotionSpan> spans, List<Step> steps, int from, int to, KerbalMotionTimeline timeline,
            KerbalBodyFacts body)
        {
            double startUT = steps[from].startUT, endUT = steps[to - 1].endUT, seconds = endUT - startUT;
            bool offGround = from > 0, toGround = to < steps.Count;
            double fastest = 0.0;
            for (int i = from; i < to; i++) fastest = Math.Max(fastest, steps[i].horizontal);

            if (offGround && toGround && !timeline.JetpackOutAt(startUT, false, out _))
            {
                if (seconds < ShortSpanSeconds) return;
                if (body.gee < RunGee && seconds < LongestSkipSeconds && fastest > 2.0 * StandSpeed)
                {
                    Push(spans, startUT, EvaMotion.Bound);
                    return;
                }
            }

            // In the air a kerbal without a jetpack falls: 3 m/s within 0.3 s at Kerbin, 2 s at the Mun.
            // One who stays slow for longer is holding a ladder. Beside a ship in space he starts on its
            // hatch ladder and stays until he moves off.
            double fallSeconds = 3.0 / Math.Max(0.05, 9.81 * body.gee) + 0.5;
            int at = from;
            bool first = true;
            while (at < to)
            {
                bool holds = Holds(steps[at], timeline);
                int stop = at;
                while (stop < to && Holds(steps[stop], timeline) == holds) stop++;
                double held = steps[stop - 1].endUT - steps[at].startUT;
                bool ladder = holds && (steps[at].space ? steps[at].besideShip && at == 0 : held > fallSeconds);
                if (ladder)
                    for (int i = at; i < stop; i++)
                        Push(spans, steps[i].startUT, Ladder(steps[i]));
                else if (first && offGround && steps[at].startUT == startUT && seconds >= HopSeconds)
                {
                    Push(spans, startUT, fastest < EvaMotionRules.JumpStillSpeed ? EvaMotion.JumpStill : EvaMotion.JumpForward);
                    Push(spans, startUT + JumpSeconds, EvaMotion.Float);
                }
                else
                    Push(spans, steps[at].startUT, EvaMotion.Float);
                first = false;
                at = stop;
            }
            if (toGround && seconds >= HopSeconds && steps[to].ground == Ground.Land
                && spans[spans.Count - 1].motion == EvaMotion.Float)
            {
                Step land = steps[to];
                Push(spans, endUT, land.horizontal < EvaMotionRules.LandStillSpeed ? EvaMotion.LandStill : EvaMotion.LandForward);
                // The first stride waits for the landing, whose clip then runs on over it.
                steps[to] = Shorten(land, Math.Min(endUT + LandSeconds, land.endUT));
            }
        }

        private static Step Shorten(Step step, double startUT)
        {
            step.startUT = startUT;
            return step;
        }

        private static bool Holds(Step step, KerbalMotionTimeline timeline)
            => step.speed < LadderMaxSpeed && !timeline.JetpackOutAt(step.startUT, false, out _);

        private static EvaMotion Ladder(Step step)
        {
            if (step.besideShip) return step.speed < ClimbSpeed ? EvaMotion.LadderIdle : EvaMotion.LadderUp;
            return step.vertical > ClimbSpeed ? EvaMotion.LadderUp
                : step.vertical < -ClimbSpeed ? EvaMotion.LadderDown : EvaMotion.LadderIdle;
        }

        private static void Push(List<KerbalMotionSpan> spans, double startUT, EvaMotion motion)
        {
            if (spans.Count > 0 && spans[spans.Count - 1].motion == motion) return;
            if (spans.Count > 0 && spans[spans.Count - 1].startUT >= startUT)
                spans.RemoveAt(spans.Count - 1);
            if (spans.Count > 0 && spans[spans.Count - 1].motion == motion) return;
            spans.Add(new KerbalMotionSpan { startUT = startUT, phaseUT = startUT, motion = motion });
        }

        // A walking kerbal's samples now and then read slow or fast for one step.
        private static void DropShort(List<KerbalMotionSpan> spans)
        {
            for (int i = 1; i < spans.Count - 1;)
            {
                bool shortStep = spans[i + 1].startUT - spans[i].startUT < ShortSpanSeconds
                    && !KerbalMotionClips.PlaysOnce(spans[i].motion);
                if (!shortStep) { i++; continue; }
                spans.RemoveAt(i);
                if (spans[i].motion == spans[i - 1].motion) spans.RemoveAt(i);
            }
        }

        private static void Overlay(
            List<KerbalMotionSpan> spans, List<Step> steps, List<PartEvent> events, List<FlagEvent> flags,
            uint pid, int evaScienceModule, KerbalBodyFacts body)
        {
            for (int i = 0; flags != null && i < flags.Count; i++)
            {
                double end = flags[i].ut;
                double start = Math.Max(end - PlantFlagSeconds, StandingSince(steps, end));
                // The game asks for the flag's name once it stands, so the kerbal may wait there longer.
                Override(spans, start, end, EvaMotion.PlantFlag, start);
            }

            double fallUT = double.NaN, chuteUT = double.NaN;
            for (int i = 0; events != null && i < events.Count; i++)
            {
                PartEvent e = events[i];
                if (e.partPersistentId != pid) continue;
                switch (e.eventType)
                {
                    case PartEventType.EvaRagdollStarted:
                        fallUT = e.ut;
                        break;
                    case PartEventType.EvaRagdollEnded:
                        if (!double.IsNaN(fallUT)) AddFall(spans, steps, fallUT, e.ut);
                        fallUT = double.NaN;
                        break;
                    case PartEventType.ParachuteDeployed:
                        if (double.IsNaN(chuteUT)) chuteUT = e.ut;
                        break;
                    case PartEventType.ParachuteCut:
                    case PartEventType.ParachuteDestroyed:
                        if (!double.IsNaN(chuteUT)) Override(spans, chuteUT, Math.Min(e.ut, LandsAt(steps, chuteUT)), EvaMotion.Chute, chuteUT);
                        chuteUT = double.NaN;
                        break;
                    case PartEventType.ScienceExperimentRun:
                        if (evaScienceModule >= 0 && e.moduleIndex == evaScienceModule)
                            AddExperiment(spans, steps, e.ut, body);
                        break;
                }
            }
            if (!double.IsNaN(chuteUT)) Override(spans, chuteUT, LandsAt(steps, chuteUT), EvaMotion.Chute, chuteUT);
            if (!double.IsNaN(fallUT)) Override(spans, fallUT, double.PositiveInfinity, EvaMotion.Ragdoll, fallUT);
        }

        // Stock clears the ragdoll state once the kerbal has got up.
        private static void AddFall(List<KerbalMotionSpan> spans, List<Step> steps, double fallUT, double upUT)
        {
            Ground ground = GroundAt(steps, upUT);
            double rising = ground == Ground.Land ? GetUpSeconds : ground == Ground.Water ? SwimUpSeconds : 0.0;
            double risesUT = Math.Max(fallUT, upUT - rising);
            Override(spans, fallUT, risesUT, EvaMotion.Ragdoll, fallUT);
            if (rising > 0.0)
                Override(spans, risesUT, upUT, ground == Ground.Land ? EvaMotion.GetUpFaceUp : EvaMotion.SwimUpFaceUp, upUT - rising);
        }

        // Which one stock plays is ruled by its EVA situations (Squad's ScienceDefs): the wingnut in free
        // space, the banana on a cold airless ground, golf on any other.
        private static void AddExperiment(List<KerbalMotionSpan> spans, List<Step> steps, double endUT, KerbalBodyFacts body)
        {
            EvaMotion motion;
            double seconds;
            if (GroundAt(steps, endUT) == Ground.Air) { motion = EvaMotion.Wingnut; seconds = WingnutSeconds; }
            else if (!body.atmosphere && body.temperature < BananaMaxKelvin) { motion = EvaMotion.Banana; seconds = BananaSeconds; }
            else { motion = EvaMotion.Golf; seconds = GolfSeconds; }
            double startUT = steps.Count > 0 ? Math.Max(endUT - seconds, steps[0].startUT) : endUT - seconds;
            Override(spans, startUT, endUT, motion, endUT - seconds);
        }

        private static Ground GroundAt(List<Step> steps, double ut)
        {
            Ground ground = Ground.Air;
            for (int i = 0; i < steps.Count && (i == 0 || steps[i].startUT <= ut); i++) ground = steps[i].ground;
            return ground;
        }

        private static double StandingSince(List<Step> steps, double ut)
        {
            double since = double.NegativeInfinity;
            for (int i = 0; i < steps.Count && steps[i].startUT < ut; i++)
                if (steps[i].horizontal >= StandSpeed) since = Math.Min(ut, steps[i].endUT);
                else if (i == 0) since = steps[i].startUT;
            return since;
        }

        private static double LandsAt(List<Step> steps, double fromUT)
        {
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].startUT > fromUT && steps[i].ground != Ground.Air) return steps[i].startUT;
            return double.PositiveInfinity;
        }

        /// <summary>Puts a motion over [startUT, endUT); what it covers goes on after it.</summary>
        private static void Override(List<KerbalMotionSpan> spans, double startUT, double endUT, EvaMotion motion, double phaseUT)
        {
            if (!(endUT > startUT)) return;
            KerbalMotionSpan after = default(KerbalMotionSpan);
            bool goesOn = false;
            int at = 0;
            while (at < spans.Count && spans[at].startUT < startUT) { after = spans[at]; goesOn = true; at++; }
            while (at < spans.Count && spans[at].startUT <= endUT) { after = spans[at]; goesOn = true; spans.RemoveAt(at); }
            spans.Insert(at, new KerbalMotionSpan { startUT = startUT, phaseUT = phaseUT, motion = motion });
            if (!goesOn || double.IsInfinity(endUT)) return;
            // A motion that plays once has been over for a while when it would come back.
            if (KerbalMotionClips.PlaysOnce(after.motion)) after.motion = EvaMotion.Idle;
            after.startUT = endUT;
            spans.Insert(at + 1, after);
        }
    }
}
