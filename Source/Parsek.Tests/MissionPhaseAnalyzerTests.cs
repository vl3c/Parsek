using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A synthetic vessel line piece for the phase analyzer, built through RecordingBuilder:
    /// sections with two frame points each, checkpoint sections, engine firings, delta-v
    /// snapshots, terminal state and orbit.
    /// </summary>
    internal sealed class ProfilePiece
    {
        private readonly RecordingBuilder b;
        private TerminalState? terminal;
        private string terminalBody;
        private double tSma, tEcc, tEpoch;
        private string launchSite;
        private string startBody = "Kerbin";
        private string startSituation;
        private string evaCrew;
        private string endBiome;
        private uint nextPid = 1;

        internal ProfilePiece(string id, string vessel = "Ship")
        {
            b = new RecordingBuilder(vessel).WithRecordingId(id).WithFormatVersion(RecordingStore.CurrentRecordingFormatVersion);
        }

        internal ProfilePiece Sec(SegmentEnvironment env, double t0, double t1, string body = "Kerbin",
            double alt0 = double.NaN, double alt1 = double.NaN, ReferenceFrame frame = ReferenceFrame.Absolute)
        {
            double a0 = double.IsNaN(alt0) ? DefaultAlt(env) : alt0;
            double a1 = double.IsNaN(alt1) ? a0 : alt1;
            var frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = t0, altitude = a0, bodyName = body, rotation = UnityEngine.Quaternion.identity },
                new TrajectoryPoint { ut = t1, altitude = a1, bodyName = body, rotation = UnityEngine.Quaternion.identity, longitude = 0.01 },
            };
            b.AddTrackSection(new TrackSection
            {
                environment = env, referenceFrame = frame, source = TrackSectionSource.Active,
                startUT = t0, endUT = t1, frames = frames, checkpoints = new List<OrbitSegment>(),
                minAltitude = (float)Math.Min(a0, a1), maxAltitude = (float)Math.Max(a0, a1), sampleRateHz = 1f,
            });
            return this;
        }

        /// <summary>A section over the given recorded points (body-fixed lat / lon / alt). A
        /// Relative section carries them as its body-fixed shadow, with anchor-local offsets
        /// <paramref name="anchorLocal"/> (or none) as its frames.</summary>
        internal ProfilePiece Points(SegmentEnvironment env, List<TrajectoryPoint> points,
            ReferenceFrame frame = ReferenceFrame.Absolute, TrackSectionSource source = TrackSectionSource.Active,
            List<TrajectoryPoint> anchorLocal = null)
        {
            double t0 = points[0].ut, t1 = points[points.Count - 1].ut;
            double lo = points.Min(p => p.altitude), hi = points.Max(p => p.altitude);
            bool relative = frame == ReferenceFrame.Relative;
            b.AddTrackSection(new TrackSection
            {
                environment = env, referenceFrame = frame, source = source,
                startUT = t0, endUT = t1,
                frames = relative ? (anchorLocal ?? new List<TrajectoryPoint>()) : points,
                bodyFixedFrames = relative ? points : null,
                checkpoints = new List<OrbitSegment>(),
                minAltitude = (float)lo, maxAltitude = (float)hi, sampleRateHz = 1f,
            });
            return this;
        }

        private static double DefaultAlt(SegmentEnvironment env)
        {
            switch (env)
            {
                case SegmentEnvironment.SurfaceMobile:
                case SegmentEnvironment.SurfaceStationary: return 70;
                case SegmentEnvironment.Atmospheric: return 30000;
                case SegmentEnvironment.Approach: return 5000;
                default: return 80000;
            }
        }

        internal ProfilePiece Cp(double t0, double t1, string body, double sma, double ecc, double inc = 0,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic, bool predicted = false, double mEp = 0)
        {
            b.AddTrackSection(new TrackSection
            {
                environment = env, referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint,
                startUT = t0, endUT = t1, frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        startUT = t0, endUT = t1, bodyName = body, semiMajorAxis = sma, eccentricity = ecc,
                        inclination = inc, epoch = t0, meanAnomalyAtEpoch = mEp, isPredicted = predicted,
                    },
                },
                minAltitude = float.NaN, maxAltitude = float.NaN, sampleRateHz = 0.1f,
            });
            return this;
        }

        internal ProfilePiece Engine(double on, double off, string part = "engine")
        {
            uint pid = nextPid++;
            b.AddPartEvent(on, pid, (int)PartEventType.EngineIgnited, part, 1f);
            b.AddPartEvent(off, pid, (int)PartEventType.EngineShutdown, part, 0f);
            return this;
        }

        /// <summary>One part event (an RCS firing's start or stop, say) at <paramref name="ut"/>.</summary>
        internal ProfilePiece PartEvent(double ut, PartEventType type, uint pid, float value = 0f, int moduleIndex = 0)
        {
            b.AddPartEvent(ut, pid, (int)type, "rcsBlock", value, moduleIndex);
            return this;
        }

        internal ProfilePiece Chute(double ut)
        {
            b.AddPartEvent(ut, 900, (int)PartEventType.ParachuteDeployed, "parachuteSingle");
            return this;
        }

        internal ProfilePiece Decouple(double ut, PartEventType type = PartEventType.Decoupled)
        {
            b.AddPartEvent(ut, 901, (int)type, "decoupler1-2");
            return this;
        }

        internal ProfilePiece Dv(double ut, DeltaVTrigger trigger, double vacuum)
        {
            b.AddDeltaVSnapshot(ut, trigger, vacuum);
            return this;
        }

        internal ProfilePiece Ends(TerminalState t, string body = null, double sma = 0, double ecc = 0, double epoch = 0)
        {
            terminal = t;
            terminalBody = body;
            tSma = sma;
            tEcc = ecc;
            tEpoch = epoch;
            return this;
        }

        internal ProfilePiece Launch(string site = "Launch Pad")
        {
            launchSite = site;
            startSituation = "Prelaunch";
            return this;
        }

        internal ProfilePiece Eva(string kerbal)
        {
            evaCrew = kerbal;
            return this;
        }

        internal ProfilePiece Biome(string biome)
        {
            endBiome = biome;
            return this;
        }

        internal ProfilePiece StartsOn(string body)
        {
            startBody = body;
            return this;
        }

        internal Recording Build()
        {
            Recording rec = RecordingStorageFixtures.MaterializeTrajectory(b);
            rec.TerminalStateValue = terminal;
            rec.TerminalOrbitBody = terminalBody;
            rec.TerminalOrbitSemiMajorAxis = tSma;
            rec.TerminalOrbitEccentricity = tEcc;
            rec.TerminalOrbitEpoch = tEpoch;
            rec.LaunchSiteName = launchSite;
            rec.StartSituation = startSituation;
            rec.StartBodyName = startBody;
            rec.EvaCrewName = evaCrew;
            rec.EndBiome = endBiome;
            List<DeltaVSnapshot> dv = b.GetDeltaVSnapshots();
            rec.DeltaVSnapshots = dv != null ? new List<DeltaVSnapshot>(dv) : null;
            return rec;
        }
    }

    /// <summary>
    /// The phase analyzer's rules one by one (design-mission-profile.md section 11.1): the
    /// atmosphere-pass table, burn names, the evidence tiers, the burn definition, delta-v,
    /// EVA lines, strata and totality.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseAnalyzerTests : IDisposable
    {
        // Stock Kerbin: radius 600 km, atmosphere 70 km.
        private const double LkoSma = 680000, LkoEcc = 0.005;
        private const double FallingSma = 450000, FallingEcc = 0.5;
        private const double MunTransferSma = 6400000, MunTransferEcc = 0.894;

        public MissionPhaseAnalyzerTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        internal static PhasePlan Analyze(params Recording[] pieces) => Analyze(null, pieces);

        internal static PhasePlan Analyze(List<ProfileAnchorInput> anchors, params Recording[] pieces)
        {
            var input = new VesselLineInput
            {
                LineId = pieces[0].RecordingId,
                LaunchBodyName = "Kerbin",
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                IsEva = !string.IsNullOrEmpty(pieces[0].EvaCrewName),
            };
            input.Pieces.AddRange(pieces);
            if (anchors != null) input.Anchors.AddRange(anchors);
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(input);
            Assert.True(MissionPhaseAnalyzer.PhasesTile(plan, out string why), why);
            return plan;
        }

        internal static string Trace(PhasePlan plan)
            => string.Join(" | ", plan.Phases.Select(p => p.Kind + "[" + p.StartUT.ToString("F1", CultureInfo.InvariantCulture)
                + "," + p.EndUT.ToString("F1", CultureInfo.InvariantCulture) + "] " + string.Join(";", p.Events.Select(e =>
                e.Kind + (e.Kind == ProfileEventKind.Burn ? ":" + e.BurnKind + "@" + e.UT.ToString("F1", CultureInfo.InvariantCulture) : "")))));

        private static string Kinds(PhasePlan plan)
            => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static List<ProfileEvent> Events(PhasePlan plan, ProfileEventKind kind)
            => MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.Kind == kind).ToList();

        private static List<ProfileEvent> Burns(PhasePlan plan) => Events(plan, ProfileEventKind.Burn);

        // A launch to a low Kerbin orbit: pad, atmosphere, falling coast, circularization.
        private static ProfilePiece Launch(string id = "root")
            => new ProfilePiece(id).Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 150)
                .Sec(SegmentEnvironment.ExoBallistic, 180, 200, alt0: 70000, alt1: 75000)
                .Cp(200, 260, "Kerbin", FallingSma, FallingEcc)
                .Sec(SegmentEnvironment.ExoBallistic, 260, 270, alt0: 79000, alt1: 79500)
                .Sec(SegmentEnvironment.ExoPropulsive, 270, 290, alt0: 79500, alt1: 80000).Engine(269, 289)
                .Sec(SegmentEnvironment.ExoBallistic, 290, 300, alt0: 80000, alt1: 80000)
                .Cp(300, 2000, "Kerbin", LkoSma, LkoEcc);

        // ------------------------------------------------------------------ launch / ascent

        // catches (todo PROFILE-STEP2-REVIEW-LEFTOVERS, "also seen"): a decoupled child line
        // starts at its separation UT, about half a second before the background recorder's
        // first sample and section; the first phase started at the first section, so the line's
        // first half second belonged to no phase, while the last phase already reached the
        // line's end. The first phase now reaches back to the line's start.
        [Fact]
        public void FirstPhase_StartsAtTheLineStart_BeforeTheFirstSection()
        {
            Recording r = new ProfilePiece("child")
                .Cp(10.52, 2000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build();
            r.ExplicitStartUT = 10.0;
            PhasePlan plan = Analyze(r);
            Assert.Equal(10.0, plan.StartUT, 6);
            Assert.True(plan.Phases.Count > 0, Trace(plan));
            Assert.Equal(plan.StartUT, plan.Phases[0].StartUT, 6);
            Assert.Equal(plan.EndUT, plan.Phases[plan.Phases.Count - 1].EndUT, 6);
        }

        // catches: the first phase reaching back to the line's start over an excluded span that
        // ends exactly at the first section's start: the span does not clip the phase (they only
        // touch), so the head extension alone would claim the excluded stretch.
        [Fact]
        public void FirstPhase_DoesNotReachBackOverAnExcludedSpan_EndingAtTheFirstSection()
        {
            Recording r = new ProfilePiece("child")
                .Cp(10.52, 2000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build();
            r.ExplicitStartUT = 10.0;
            var input = new VesselLineInput
            {
                LineId = "child", LaunchBodyName = "Kerbin", BodyFacts = RecordingOptimizer.StockBodyFacts,
            };
            input.Pieces.Add(r);
            input.ExcludedSpans.Add(new ProfileSpan(10.0, 10.52));
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(input);
            Assert.Equal(10.0, plan.StartUT, 6);
            Assert.True(plan.Phases.Count > 0, Trace(plan));
            Assert.False(plan.Phases[0].Clipped, Trace(plan));
            Assert.Equal(10.52, plan.Phases[0].StartUT, 6);
            Assert.All(plan.Phases, p => Assert.True(p.StartUT >= 10.52 - 1e-6, Trace(plan)));
        }

        // catches: the overlap predicate the head extension reads: a span touching an end of
        // the stretch does not overlap it, any span reaching inside it does.
        [Theory]
        [InlineData(10.0, 10.52, true)]
        [InlineData(5.0, 10.52, true)]
        [InlineData(10.2, 10.3, true)]
        [InlineData(5.0, 10.0, false)]
        [InlineData(10.52, 20.0, false)]
        public void ExcludedSpanOverlaps_TouchingIsNotOverlapping(double start, double end, bool expected)
        {
            var spans = new List<ProfileSpan> { new ProfileSpan(start, end) };
            Assert.Equal(expected, MissionPhaseAnalyzer.ExcludedSpanOverlaps(spans, 10.0, 10.52));
        }

        // catches (todo FRM-2-FIRST-ORBIT-GROUP-START-MOVED): the first phase reaching back over
        // more than a recorder start gap (a points-only ascent before the first conic), or not
        // reaching back over a child line's half-second separation gap.
        [Theory]
        [InlineData(10.0, 10.52, true)]
        [InlineData(10.0, 12.0, true)]
        [InlineData(10.0, 12.01, false)]
        [InlineData(81.16, 281.16, false)]
        [InlineData(10.52, 10.52, false)]
        public void HeadReachesLineStart_OnlyOverARecorderStartGap(double lineStart, double headStart, bool expected)
        {
            Assert.Equal(expected, MissionPhaseAnalyzer.HeadReachesLineStart(
                lineStart, headStart, new List<ProfileSpan>()));
        }

        [Fact]
        public void HeadReachesLineStart_NotOverAnExcludedSpan()
        {
            Assert.False(MissionPhaseAnalyzer.HeadReachesLineStart(
                10.0, 10.52, new List<ProfileSpan> { new ProfileSpan(10.1, 10.3) }));
        }

        // A launch to a low Kerbin orbit whose last section (the parking conic) ends at 2000,
        // then flat points with no section from 2000 + firstGap to tailEnd (todo
        // PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL).
        internal static Recording LaunchWithPointsTail(double firstGap, double tailEnd)
        {
            Recording r = Launch().Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build();
            var uts = new List<double>();
            for (double ut = 2000 + firstGap; ut < tailEnd - 1e-9; ut += 100) uts.Add(ut);
            uts.Add(tailEnd);
            foreach (double ut in uts)
                r.Points.Add(new TrajectoryPoint
                {
                    ut = ut, altitude = 80000, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity,
                });
            return r;
        }

        private static PhasePlan AnalyzeExcluding(Recording r, params ProfileSpan[] spans)
        {
            var input = new VesselLineInput
            {
                LineId = r.RecordingId, LaunchBodyName = "Kerbin", BodyFacts = RecordingOptimizer.StockBodyFacts,
            };
            input.Pieces.Add(r);
            input.ExcludedSpans.AddRange(spans);
            return MissionPhaseAnalyzer.Analyze(input);
        }

        // catches (todo PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL, the mirror of
        // FRM-2-FIRST-ORBIT-GROUP-START-MOVED): flown points past the last section (600 s with
        // no section) folded into the last phase, the Orbit reaching on to 2600; they are now
        // their own "In space" phase, and the phases still tile the whole line.
        [Fact]
        public void LastPhase_DoesNotSwallowAPointsOnlyTail()
        {
            var end = new List<ProfileAnchorInput> { new ProfileAnchorInput { Kind = ProfileEventKind.End, UT = 2600 } };
            PhasePlan plan = Analyze(end, LaunchWithPointsTail(100, 2600));
            Assert.Equal(2600, plan.EndUT, 6);
            ProfilePhase orbit = plan.Phases.Last(p => p.Kind == ProfilePhaseKind.Orbit);
            Assert.Equal(2000, orbit.EndUT, 6);
            ProfilePhase tail = plan.Phases[plan.Phases.Count - 1];
            Assert.Equal(ProfilePhaseKind.Unclassified, tail.Kind);
            Assert.Equal(MissionPhaseAnalyzer.ReasonNoRuleClaimedIt, tail.UnclassifiedReason);
            Assert.Equal(2000, tail.StartUT, 6);
            Assert.Equal(2600, tail.EndUT, 6);
            Assert.Equal("Kerbin", tail.Body);
            Assert.Contains(tail.Events, e => e.Kind == ProfileEventKind.End);
            Assert.Equal(plan.StartUT, plan.Phases[0].StartUT, 6);
        }

        // catches: the tail rule cutting the last phase short over a recorder end gap (the last
        // boundary sample a second and a half after the last section).
        [Fact]
        public void LastPhase_ReachesTheLineEnd_OverARecorderEndGap()
        {
            PhasePlan plan = Analyze(LaunchWithPointsTail(1.5, 2001.5));
            Assert.Equal(2001.5, plan.EndUT, 6);
            ProfilePhase last = plan.Phases[plan.Phases.Count - 1];
            Assert.Equal(ProfilePhaseKind.Orbit, last.Kind);
            Assert.Equal(2001.5, last.EndUT, 6);
        }

        // catches: the tail rule bounding by length alone. A line's end stamped past its data
        // (destroyed while on rails, a landed chain piece with no samples; 233 to 360 s on three
        // committed fixture recordings) is the vessel still on its last section's course, so the
        // last phase keeps it however long it is.
        [Fact]
        public void LastPhase_KeepsAStampedEndWithNoData()
        {
            Recording r = Launch().Ends(TerminalState.Destroyed, "Kerbin").Build();
            r.ExplicitEndUT = 2400;
            PhasePlan plan = Analyze(r);
            Assert.Equal(2400, plan.EndUT, 6);
            ProfilePhase last = plan.Phases[plan.Phases.Count - 1];
            Assert.Equal(ProfilePhaseKind.Orbit, last.Kind);
            Assert.Equal(2400, last.EndUT, 6);
            Assert.DoesNotContain(plan.Phases, p => p.Kind == ProfilePhaseKind.Unclassified);
        }

        // catches: a tail reaching over the include set's cut. The tail is given before the
        // include set clips the phases: a points tail under an excluded span is dropped (no
        // phase claims it), and a stamped tail under one is clipped back to the last section.
        [Fact]
        public void Tail_NeverReachesOverAnExcludedSpan()
        {
            PhasePlan points = AnalyzeExcluding(LaunchWithPointsTail(100, 2600), new ProfileSpan(2000, 2600));
            Assert.Equal(2000, points.Phases[points.Phases.Count - 1].EndUT, 6);
            Assert.False(points.Phases[points.Phases.Count - 1].Clipped, Trace(points));
            Assert.Equal(1, points.DroppedByInclude);

            Recording stamped = Launch().Ends(TerminalState.Destroyed, "Kerbin").Build();
            stamped.ExplicitEndUT = 2400;
            PhasePlan plan = AnalyzeExcluding(stamped, new ProfileSpan(2000, 2400));
            ProfilePhase last = plan.Phases[plan.Phases.Count - 1];
            Assert.Equal(ProfilePhaseKind.Orbit, last.Kind);
            Assert.Equal(2000, last.EndUT, 6);
            Assert.True(last.Clipped, Trace(plan));
        }

        // catches: the tail predicate: flown data at most a recorder end gap past the last
        // section keeps the last phase reaching the line's end, any later sample does not.
        [Theory]
        [InlineData(2000.0, double.NegativeInfinity, true)]
        [InlineData(2000.0, 1990.0, true)]
        [InlineData(2000.0, 2000.0, true)]
        [InlineData(2000.0, 2002.0, true)]
        [InlineData(2000.0, 2002.01, false)]
        [InlineData(2000.0, 2600.0, false)]
        public void TailReachesLineEnd_OnlyOverARecorderEndGap(double lastSectionEnd, double lastFlown, bool expected)
        {
            Assert.Equal(expected, MissionPhaseAnalyzer.TailReachesLineEnd(lastSectionEnd, lastFlown));
        }

        // A launch to a low Kerbin orbit whose last section ends at 2000, Parsek's predicted
        // ending a coast on the same conic to coastEnd (an earlier mission's vessel left in
        // orbit, before a later mission docks with it).
        private static Recording LaunchWithPredictedCoast(double coastEnd)
        {
            Recording r = Launch().Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build();
            r.TerminalPredicted = true;
            r.OrbitSegments.Add(PredictedLkoConic(2000, coastEnd));
            return r;
        }

        private static OrbitSegment PredictedLkoConic(double start, double end) => new OrbitSegment
        {
            startUT = start, endUT = end, epoch = start, bodyName = "Kerbin",
            semiMajorAxis = LkoSma, eccentricity = LkoEcc, isPredicted = true,
        };

        private static List<ProfileAnchorInput> EndAt(double ut)
            => new List<ProfileAnchorInput> { new ProfileAnchorInput { Kind = ProfileEventKind.End, UT = ut } };

        private static void AssertOrbitReachesTheEnd(PhasePlan plan, double endUT)
        {
            Assert.Equal(endUT, plan.EndUT, 6);
            ProfilePhase last = plan.Phases[plan.Phases.Count - 1];
            Assert.True(last.Kind == ProfilePhaseKind.Orbit, Trace(plan));
            Assert.Equal(endUT, last.EndUT, 6);
            Assert.Contains(last.Events, e => e.Kind == ProfileEventKind.End);
            Assert.DoesNotContain(plan.Phases, p => p.Kind == ProfilePhaseKind.Unclassified);
        }

        // catches (review of PR 3108): a takeover after the predicted end (a later mission
        // docks with the vessel after its predicted coast ended) makes the coast recorded
        // history by clearing isPredicted and adds no section; the tail rule read that conic
        // as flown data no section carries, so the vessel's final hour in orbit became "In
        // space" and the End landed there. The sectionless recorded conic is a coast section.
        [Fact]
        public void TakeoverAfterThePredictedEnd_KeepsTheRecordedCoastInTheLastPhase()
        {
            Recording r = LaunchWithPredictedCoast(3000);
            AssertOrbitReachesTheEnd(Analyze(EndAt(3000), r), 3000);

            PredictedEndingDropResult drop = PredictedEndingTakeover.DropPredictedEndingForTakeover(r, 3500, "probe");
            Assert.Equal("takeover-after-predicted-end", drop.Reason);
            Assert.False(r.OrbitSegments[r.OrbitSegments.Count - 1].isPredicted);
            r.ExplicitEndUT = 3500;
            r.StampTerminalState(TerminalState.Docked, "test");

            PhasePlan plan = Analyze(EndAt(3500), r);
            AssertOrbitReachesTheEnd(plan, 3500);
            Assert.True(double.IsNaN(plan.PredictedFromUT), Trace(plan));
        }

        // catches (review of PR 3108): the takeover's kept coast (the vessel still on the
        // predicted conic when a later mission docks with it) is recorded history with no
        // section; it read as an "In space" tail instead of the orbit it was.
        [Fact]
        public void TakeoverKeptCoast_StaysInTheLastPhase()
        {
            Recording r = LaunchWithPredictedCoast(4000);
            OrbitSegment live = PredictedLkoConic(2000, 4000);
            live.isPredicted = false;
            PredictedEndingDropResult drop = PredictedEndingTakeover.DropPredictedEndingForTakeover(r, 3000, "probe",
                new TakeoverCoastEvidence { LiveOrbit = live, GravParameter = 3.5316e12 });
            Assert.True(drop.CoastKeptToTakeover, drop.CoastDecision);
            Assert.Equal(3000, r.OrbitSegments[r.OrbitSegments.Count - 1].endUT, 6);
            Assert.False(r.OrbitSegments[r.OrbitSegments.Count - 1].isPredicted);
            r.ExplicitEndUT = 3000;
            r.StampTerminalState(TerminalState.Docked, "test");

            AssertOrbitReachesTheEnd(Analyze(EndAt(3000), r), 3000);
        }

        // catches (review of PR 3108, note 1): a dock inside a flown tail. The phase before the
        // tail reached over the tail up to the dock, the undock's resume of it was a zero-length
        // phase, and the stretch after it the only "In space". The phase before now ends at the
        // last section, the tail reads "In space" around a Docked phase from the dock to the
        // undock, and with no undock the Docked phase reaches the line's end.
        [Fact]
        public void DockInsideAFlownTail_IsADockedPhase_BetweenInSpacePhases()
        {
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 2300, RefName = "Station" },
                new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = 2400, RefName = "Station" },
                new ProfileAnchorInput { Kind = ProfileEventKind.End, UT = 2600 },
            };
            PhasePlan plan = Analyze(anchors, LaunchWithPointsTail(100, 2600));
            List<ProfilePhase> tail = plan.Phases.Where(p => p.StartUT >= 2000 - 1e-6).ToList();
            Assert.True(tail.Count == 3, Trace(plan));
            Assert.Equal(2000, plan.Phases.Last(p => p.Kind == ProfilePhaseKind.Orbit).EndUT, 6);
            Assert.Equal(ProfilePhaseKind.Unclassified, tail[0].Kind);
            Assert.Equal(2000, tail[0].StartUT, 6);
            Assert.Equal(2300, tail[0].EndUT, 6);
            Assert.Equal(ProfilePhaseKind.Docked, tail[1].Kind);
            Assert.Equal(2300, tail[1].StartUT, 6);
            Assert.Equal(2400, tail[1].EndUT, 6);
            Assert.Equal(ProfilePhaseKind.Unclassified, tail[2].Kind);
            Assert.Equal(2400, tail[2].StartUT, 6);
            Assert.Equal(2600, tail[2].EndUT, 6);
            Assert.Contains(tail[2].Events, e => e.Kind == ProfileEventKind.End);
            for (int i = 1; i < plan.Phases.Count; i++)
                Assert.Equal(plan.Phases[i - 1].EndUT, plan.Phases[i].StartUT, 6);

            anchors.RemoveAt(1);
            PhasePlan noUndock = Analyze(anchors, LaunchWithPointsTail(100, 2600));
            ProfilePhase last = noUndock.Phases[noUndock.Phases.Count - 1];
            Assert.True(last.Kind == ProfilePhaseKind.Docked, Trace(noUndock));
            Assert.Equal(2300, last.StartUT, 6);
            Assert.Equal(2600, last.EndUT, 6);
            Assert.Equal(2000, noUndock.Phases[noUndock.Phases.Count - 3].EndUT, 6);
        }

        // catches: a launch to orbit read as anything but Prelaunch -> Ascent -> Circularization
        // -> Orbit, with the circularization burn timed by its engine.
        [Fact]
        public void LaunchToOrbit_ReadsAscentCircularizationOrbit()
        {
            PhasePlan plan = Analyze(Launch().Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build());
            Assert.Equal("Prelaunch,Ascent,Circularization,Orbit", Kinds(plan));
            ProfileEvent circ = Burns(plan).Single();
            Assert.Equal(ProfileBurnKind.Circularization, circ.BurnKind);
            Assert.Equal(269, circ.UT, 3);
            Assert.Equal(289, circ.EndUT, 3);
            Assert.True(circ.EngineTimed);
            Assert.Single(Events(plan, ProfileEventKind.Liftoff));
            Assert.Single(Events(plan, ProfileEventKind.AtmosphereExit));
            Assert.Equal(5, plan.Phases[1].StartUT, 3);
            Assert.Equal(180, plan.Phases[1].EndUT, 3);
        }

        // catches: a takeoff that never reaches space read as a launch (an aircraft flight).
        [Fact]
        public void Takeoff_NeverReachingSpace_IsAFlight()
        {
            Recording r = new ProfilePiece("plane").Launch("Runway")
                .Sec(SegmentEnvironment.SurfaceMobile, 0, 20)
                .Sec(SegmentEnvironment.Atmospheric, 20, 600, alt0: 70, alt1: 3000)
                .Sec(SegmentEnvironment.SurfaceMobile, 600, 660)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Prelaunch,Flight,SurfaceStay", Kinds(plan));
            Assert.Single(Events(plan, ProfileEventKind.Touchdown));
        }

        // catches: a hop into space that never reaches an orbit read as an ascent.
        [Fact]
        public void SuborbitalHop_ReadsSuborbitalFlightThenReentry()
        {
            Recording r = new ProfilePiece("hop").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 100, alt0: 100, alt1: 70000).Engine(4, 60)
                .Sec(SegmentEnvironment.ExoBallistic, 100, 200, alt0: 70000, alt1: 85000)
                .Sec(SegmentEnvironment.ExoBallistic, 200, 300, alt0: 85000, alt1: 70000)
                .Sec(SegmentEnvironment.Atmospheric, 300, 500, alt0: 70000, alt1: 70)
                .Sec(SegmentEnvironment.SurfaceStationary, 500, 560)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Prelaunch,SuborbitalHop,Reentry,SurfaceStay", Kinds(plan));
            Assert.Equal(85000, plan.Phases[1].MaxAltitude, 0);
        }

        // catches: a rocket destroyed in the air during its launch read as an aircraft flight.
        [Fact]
        public void CrashDuringAscent_IsAnAbortedAscent()
        {
            Recording r = new ProfilePiece("crash").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 40, alt0: 100, alt1: 4000).Engine(4, 40)
                .Ends(TerminalState.Destroyed).Build();
            PhasePlan plan = Analyze(new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.End, UT = 40, Terminal = TerminalState.Destroyed },
            }, r);
            Assert.Equal("Prelaunch,Ascent", Kinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleAbortedAscent, plan.Phases[1].Rule);
            Assert.Contains(plan.Phases[1].Events, e => e.Kind == ProfileEventKind.End);
        }

        // catches: an airless ascent (surface -> low band -> space) not read as an ascent.
        [Fact]
        public void AirlessLaunch_ReadsAscentThroughTheLowBand()
        {
            Recording r = new ProfilePiece("munlaunch").StartsOn("Mun")
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 10, "Mun", 3000, 3000)
                .Sec(SegmentEnvironment.Approach, 10, 60, "Mun", 3000, 25000).Engine(9, 55)
                .Sec(SegmentEnvironment.ExoBallistic, 60, 100, "Mun", 25000, 30000)
                .Cp(100, 400, "Mun", 190000, 0.5)
                .Sec(SegmentEnvironment.ExoPropulsive, 400, 420, "Mun", 30000, 30000).Engine(399, 419)
                .Cp(420, 3000, "Mun", 235000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 235000, 0.01, 3000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("SurfaceStay,Ascent,Circularization,Orbit", Kinds(plan));
            Assert.Equal(ProfileBurnKind.Circularization, Burns(plan).Single().BurnKind);
        }

        // ------------------------------------------------------------------ atmosphere passes

        private static ProfilePiece FromSpace(string id, double sma, double ecc)
            => new ProfilePiece(id).Cp(0, 1000, "Kerbin", sma, ecc);

        // catches: rule direct-entry (one pass, no exit) not reading as Reentry.
        [Fact]
        public void DirectEntry_IsReentryFromTheFirstEntry()
        {
            Recording r = FromSpace("de", 6000000, 0.89)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1300, alt0: 70000, alt1: 100).Chute(1200)
                .Sec(SegmentEnvironment.SurfaceStationary, 1300, 1400)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Reentry,SurfaceStay", Kinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleDirectEntry, plan.Phases[1].Rule);
            Assert.Single(Events(plan, ProfileEventKind.AtmosphereEntry));
            Assert.Single(Events(plan, ProfileEventKind.ParachutesDeployed));
        }

        // catches: rule skip-entry: a hop out under 2 minutes is the same pass (a Skip event),
        // never a second pass.
        [Fact]
        public void SkipEntry_HopUnderTwoMinutes_IsOnePassWithASkip()
        {
            Recording r = FromSpace("skip", 6000000, 0.89)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1100, alt0: 70000, alt1: 55000)
                .Sec(SegmentEnvironment.ExoBallistic, 1100, 1160, alt0: 70000, alt1: 71000)
                .Sec(SegmentEnvironment.Atmospheric, 1160, 1500, alt0: 70000, alt1: 100)
                .Sec(SegmentEnvironment.SurfaceStationary, 1500, 1600)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            ProfilePhase reentry = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Reentry);
            Assert.Equal(MissionPhaseAnalyzer.RuleSkipEntry, reentry.Rule);
            Assert.Equal(1000, reentry.StartUT, 3);
            Assert.Single(Events(plan, ProfileEventKind.Skip));
            Assert.Empty(Events(plan, ProfileEventKind.AtmosphereExit));
        }

        // catches: a hop out over 2 minutes folded into the same pass: two passes, the last
        // landing, read as brake-then-land (Aerocapture, then Reentry from the last entry).
        [Fact]
        public void HopOverTwoMinutes_ThenLanding_IsBrakeThenLand()
        {
            Recording r = FromSpace("btl", -1000000, 1.65)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1100, alt0: 70000, alt1: 50000)
                .Sec(SegmentEnvironment.ExoBallistic, 1100, 2000, alt0: 70000, alt1: 70000)
                .Sec(SegmentEnvironment.Atmospheric, 2000, 2400, alt0: 70000, alt1: 100)
                .Sec(SegmentEnvironment.SurfaceStationary, 2400, 2500)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Transfer,Aerocapture,Reentry,SurfaceStay", Kinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleBrakeThenLand, plan.Phases[2].Rule);
            Assert.Equal(2000, plan.Phases[2].StartUT, 3);
        }

        // catches: rule aerocapture with STORED evidence: escaping before, bound after, a raise
        // burn ends the phase and names itself Periapsis raise.
        [Fact]
        public void Aerocapture_StoredEvidence_EndsAtTheRaiseBurn()
        {
            Recording r = FromSpace("ac", -1000000, 1.65)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 70000, alt1: 45000)
                .Cp(1200, 3000, "Kerbin", 900000, 0.27)
                .Sec(SegmentEnvironment.ExoPropulsive, 3000, 3010, alt0: 300000, alt1: 300000).Engine(2999, 3009)
                .Cp(3010, 6000, "Kerbin", 1000000, 0.2)
                .Ends(TerminalState.Orbiting, "Kerbin", 1000000, 0.2, 6000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Transfer,Aerocapture,Orbit", Kinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleAerocapture, plan.Phases[1].Rule);
            Assert.Equal(ProfileBurnKind.PeriapsisRaise, Burns(plan).Single().BurnKind);
            Assert.Equal(3009, plan.Phases[1].EndUT, 3);
        }

        // catches: rule aerocapture with STRUCTURAL evidence only (no orbit sample after the
        // pass; the next pass recurs with no burn, so the orbit after was bound).
        [Fact]
        public void Aerocapture_StructuralEvidence_TwoPassesThenRaise()
        {
            Recording r = FromSpace("acs", -1000000, 1.65)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 70000, alt1: 45000)
                .Sec(SegmentEnvironment.ExoBallistic, 1200, 4000, alt0: 70000, alt1: 70000)
                .Sec(SegmentEnvironment.Atmospheric, 4000, 4200, alt0: 70000, alt1: 50000)
                .Sec(SegmentEnvironment.ExoBallistic, 4200, 5000, alt0: 70000, alt1: 200000)
                .Sec(SegmentEnvironment.ExoPropulsive, 5000, 5010, alt0: 200000, alt1: 200000).Engine(4999, 5009)
                .Cp(5010, 8000, "Kerbin", 1000000, 0.2)
                .Ends(TerminalState.Orbiting, "Kerbin", 1000000, 0.2, 8000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Transfer,Aerocapture,Orbit", Kinds(plan));
            Assert.Equal(2, Events(plan, ProfileEventKind.Pass).Count);
        }

        // catches: rule aerobraking: a campaign of passes from a bound orbit with Pe in the
        // air, one Pass n event each, ended by the raise burn.
        [Fact]
        public void AerobrakingCampaign_OnePassEventEach_EndsAtTheRaise()
        {
            Recording r = FromSpace("ab", 900000, 0.27)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 70000, alt1: 55000)
                .Cp(1200, 3000, "Kerbin", 850000, 0.23)
                .Sec(SegmentEnvironment.Atmospheric, 3000, 3200, alt0: 70000, alt1: 56000)
                .Cp(3200, 5000, "Kerbin", 800000, 0.18)
                .Sec(SegmentEnvironment.Atmospheric, 5000, 5200, alt0: 70000, alt1: 57000)
                .Cp(5200, 7000, "Kerbin", 760000, 0.13)
                .Sec(SegmentEnvironment.ExoPropulsive, 7000, 7010, alt0: 100000, alt1: 100000).Engine(6999, 7009)
                .Cp(7010, 9000, "Kerbin", 780000, 0.05)
                .Ends(TerminalState.Orbiting, "Kerbin", 780000, 0.05, 9000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Aerobraking,Orbit", Kinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleAerobraking, plan.Phases[1].Rule);
            Assert.Equal(new[] { 1, 2, 3 }, Events(plan, ProfileEventKind.Pass).Select(e => e.Count).ToArray());
        }

        // catches: an aerobraking campaign that ends in a landing read as anything but
        // Aerobraking then Reentry from the final pass's entry.
        [Fact]
        public void AerobrakingCampaign_EndingInALanding_EndsWithReentry()
        {
            Recording r = FromSpace("abl", 900000, 0.27)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 70000, alt1: 55000)
                .Cp(1200, 3000, "Kerbin", 850000, 0.23)
                .Sec(SegmentEnvironment.Atmospheric, 3000, 3600, alt0: 70000, alt1: 100)
                .Sec(SegmentEnvironment.SurfaceStationary, 3600, 3700)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Aerobraking,Reentry,SurfaceStay", Kinds(plan));
            Assert.Equal(3000, plan.Phases[2].StartUT, 3);
        }

        // catches: rule braking-flyby: escaping before and after the pass is an atmospheric
        // flyby, a sub-phase of the transfer, never a capture.
        [Fact]
        public void BrakingFlyby_IsAnAtmosphericFlybySubPhase()
        {
            Recording r = new ProfilePiece("bf")
                .Cp(0, 1000, "Kerbin", -1000000, 1.65)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1100, alt0: 70000, alt1: 60000)
                .Cp(1100, 3000, "Kerbin", -1200000, 1.6)
                .Ends(TerminalState.Orbiting, "Kerbin", -1200000, 1.6, 3000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Transfer", Kinds(plan));
            ProfilePhase sub = plan.Phases[0].SubPhases.Single();
            Assert.Equal(ProfilePhaseKind.AtmosphericFlyby, sub.Kind);
            Assert.Equal(MissionPhaseAnalyzer.RuleBrakingFlyby, sub.Rule);
        }

        // catches: rule unknown-pass: a pass that exits with nothing later to decide stays a
        // neutral Atmosphere pass.
        [Fact]
        public void UnknownPass_StaysANeutralAtmospherePass()
        {
            Recording r = new ProfilePiece("up")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 500, alt0: 200000, alt1: 70000)
                .Sec(SegmentEnvironment.Atmospheric, 500, 600, alt0: 70000, alt1: 60000)
                .Sec(SegmentEnvironment.ExoBallistic, 600, 1000, alt0: 70000, alt1: 150000)
                .Build();
            PhasePlan plan = Analyze(r);
            Assert.Contains(plan.Phases, p => p.Kind == ProfilePhaseKind.AtmospherePass
                && p.Rule == MissionPhaseAnalyzer.RuleUnknownPass);
        }

        // ------------------------------------------------------------------ the pass table itself

        private static MissionPhaseAnalyzer.PassGroupFacts Pass(int passes, int hops, ProfileOrbitEnergy before,
            bool exits, bool exitsBound = false, bool exitsEscaping = false, bool raise = false, bool endsInSpace = false)
            => new MissionPhaseAnalyzer.PassGroupFacts
            {
                Passes = passes, Hops = hops, EnergyBefore = before, Exits = exits, ExitsBound = exitsBound,
                ExitsEscaping = exitsEscaping, RaiseBurn = raise, LineEndsInSpace = endsInSpace,
            };

        // catches: a row of the atmosphere-pass table matching the wrong facts (one positive and
        // one negative case per rule, through the same matcher the analyzer uses).
        [Theory]
        [InlineData(MissionPhaseAnalyzer.RuleDirectEntry, 1, 0, (int)ProfileOrbitEnergy.Bound, false, false, false, false, false)]
        [InlineData(MissionPhaseAnalyzer.RuleSkipEntry, 1, 2, (int)ProfileOrbitEnergy.Escaping, false, false, false, false, false)]
        [InlineData(MissionPhaseAnalyzer.RuleBrakeThenLand, 3, 0, (int)ProfileOrbitEnergy.Escaping, false, false, false, false, false)]
        [InlineData(MissionPhaseAnalyzer.RuleAerocapture, 1, 0, (int)ProfileOrbitEnergy.Escaping, true, true, false, true, false)]
        [InlineData(MissionPhaseAnalyzer.RuleAerocapture, 1, 0, (int)ProfileOrbitEnergy.Escaping, true, true, false, false, true)]
        [InlineData(MissionPhaseAnalyzer.RuleAerobraking, 2, 0, (int)ProfileOrbitEnergy.Bound, true, false, false, true, false)]
        [InlineData(MissionPhaseAnalyzer.RuleBrakingFlyby, 1, 0, (int)ProfileOrbitEnergy.Escaping, true, false, true, false, true)]
        [InlineData(MissionPhaseAnalyzer.RuleUnknownPass, 1, 0, (int)ProfileOrbitEnergy.Unknown, true, false, false, false, true)]
        [InlineData(MissionPhaseAnalyzer.RuleUnknownPass, 1, 0, (int)ProfileOrbitEnergy.Bound, true, false, false, false, true)]
        public void PassTable_EachRowMatchesItsFacts(string rule, int passes, int hops, int before,
            bool exits, bool exitsBound, bool exitsEscaping, bool raise, bool endsInSpace)
        {
            var facts = Pass(passes, hops, (ProfileOrbitEnergy)before, exits, exitsBound, exitsEscaping, raise, endsInSpace);
            Assert.Equal(rule, MissionPhaseAnalyzer.MatchPassRule(MissionPhaseAnalyzer.PassRules(), facts).Name);
        }

        // catches: a rule table that is not data in priority order, a rule outside its
        // stratum, or a table with no rule that claims every leftover (totality).
        [Fact]
        public void RuleTables_AreOrderedData_InTheirStrata_WithACatchAll()
        {
            MissionPhaseAnalyzer.PassRule[] passes = MissionPhaseAnalyzer.PassRules();
            Assert.All(passes, r => Assert.Equal(MissionPhaseAnalyzer.PassStratum, r.Stratum));
            Assert.Equal(passes.Select(r => r.Priority).OrderBy(p => p), passes.Select(r => r.Priority));
            Assert.Equal(passes.Length, passes.Select(r => r.Priority).Distinct().Count());
            Assert.Equal(passes.Length, passes.Select(r => r.Name).Distinct().Count());
            Assert.True(passes[passes.Length - 1].Match(default(MissionPhaseAnalyzer.PassGroupFacts)));

            MissionPhaseAnalyzer.BurnRule[] burns = MissionPhaseAnalyzer.BurnRules();
            Assert.All(burns, r => Assert.Equal(MissionPhaseAnalyzer.BurnStratum, r.Stratum));
            Assert.Equal(burns.Select(r => r.Priority).OrderBy(p => p), burns.Select(r => r.Priority));
            Assert.Equal(burns.Length, burns.Select(r => r.Priority).Distinct().Count());
            Assert.True(burns[burns.Length - 1].Match(default(MissionPhaseAnalyzer.BurnFacts)));
            // A lower stratum runs before the one that reads it: passes (c) before burns (d).
            Assert.True(MissionPhaseAnalyzer.PassStratum < MissionPhaseAnalyzer.BurnStratum);
        }

        // ------------------------------------------------------------------ burn names (table 4.4)

        private static ProfileOrbit O(ProfileOrbitEnergy e, ProfilePeriapsis pe, string encounter = null,
            ProfileEvidenceTier tier = ProfileEvidenceTier.Stored)
            => new ProfileOrbit { Tier = tier, Energy = e, Periapsis = pe, Encounter = encounter };

        private static readonly ProfileOrbit InOrbit = O(ProfileOrbitEnergy.Bound, ProfilePeriapsis.Clear);
        private static readonly ProfileOrbit FallingO = O(ProfileOrbitEnergy.Bound, ProfilePeriapsis.SubSurface);
        private static readonly ProfileOrbit LeavingO = O(ProfileOrbitEnergy.Bound, ProfilePeriapsis.Clear, "Mun");
        private static readonly ProfileOrbit EscapingO = O(ProfileOrbitEnergy.Escaping, ProfilePeriapsis.Clear);
        private static readonly ProfileOrbit InAir = O(ProfileOrbitEnergy.Bound, ProfilePeriapsis.InAir);

        private static ProfileBurnKind Name(ProfileOrbit before, ProfileOrbit after, bool atmo = true,
            bool inTransfer = false, double toDock = double.NaN, bool plane = false, bool launchTarget = false,
            bool afterPass = false)
        {
            var f = new MissionPhaseAnalyzer.BurnFacts
            {
                BeforeOrbit = before, AfterOrbit = after, Before = before.Kind, After = after.Kind,
                BodyHasAtmosphere = atmo, InTransfer = inTransfer, DockAhead = !double.IsNaN(toDock),
                SecondsToDock = toDock, PlaneChange = plane, TargetIsLaunchBody = launchTarget,
                HasEncounter = !string.IsNullOrEmpty(after.Encounter), AfterPass = afterPass,
            };
            MissionPhaseAnalyzer.BurnRule rule = MissionPhaseAnalyzer.MatchBurnRule(MissionPhaseAnalyzer.BurnRules(), f);
            return rule.Names(f);
        }

        // catches: a row of table 4.4 naming the wrong burn.
        [Fact]
        public void BurnTable_NamesEachRow()
        {
            Assert.Equal(ProfileBurnKind.Circularization, Name(FallingO, InOrbit));
            Assert.Equal(ProfileBurnKind.Injection, Name(FallingO, LeavingO));
            Assert.Equal(ProfileBurnKind.Transfer, Name(InOrbit, LeavingO));
            Assert.Equal(ProfileBurnKind.Return, Name(InOrbit, LeavingO, launchTarget: true));
            Assert.Equal(ProfileBurnKind.Escape, Name(InOrbit, EscapingO));
            Assert.Equal(ProfileBurnKind.Correction, Name(LeavingO, LeavingO));
            Assert.Equal(ProfileBurnKind.Correction, Name(FallingO, FallingO, inTransfer: true));
            Assert.Equal(ProfileBurnKind.Capture, Name(LeavingO, InOrbit));
            Assert.Equal(ProfileBurnKind.CaptureAerobraking, Name(EscapingO, InAir));
            Assert.Equal(ProfileBurnKind.PeriapsisRaise, Name(InAir, InOrbit, afterPass: true));
            Assert.Equal(ProfileBurnKind.Circularization, Name(InAir, InOrbit));
            Assert.Equal(ProfileBurnKind.Deorbit, Name(InOrbit, FallingO));
            Assert.Equal(ProfileBurnKind.Deorbit, Name(InOrbit, FallingO, atmo: false));
            Assert.Equal(ProfileBurnKind.Phasing, Name(InOrbit, InOrbit, toDock: 1200));
            Assert.Equal(ProfileBurnKind.Approach, Name(InOrbit, InOrbit, toDock: 300));
            Assert.Equal(ProfileBurnKind.PlaneChange, Name(InOrbit, InOrbit, plane: true));
            Assert.Equal(ProfileBurnKind.OrbitChange, Name(InOrbit, InOrbit));
            Assert.Equal(ProfileBurnKind.Unknown, Name(default(ProfileOrbit), default(ProfileOrbit)));
        }

        // catches: hindsight missing: the same in-orbit burn is a phasing burn when a dock
        // follows in that orbit and an orbit change when none does.
        [Fact]
        public void InOrbitBurn_IsPhasingOnlyWhenADockFollows()
        {
            Func<Recording> line = () => new ProfilePiece("ph")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Cp(1010, 3000, "Kerbin", 700000, 0.02)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.02, 3000).Build();
            PhasePlan alone = Analyze(line());
            Assert.Equal(ProfileBurnKind.OrbitChange, Burns(alone).Single().BurnKind);
            PhasePlan docked = Analyze(new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 2500, RefName = "Station", OwnShipAbsorbed = true },
            }, line());
            Assert.Equal(ProfileBurnKind.Phasing, Burns(docked).Single().BurnKind);
            Assert.Equal("Orbit,Rendezvous,Docked", Kinds(docked));
        }

        // catches: a plane change read as an orbit change (inclination moves over 2 deg, Ap and
        // Pe hold within 5 %).
        [Fact]
        public void PlaneChange_InclinationMovesShapeHolds()
        {
            Recording r = new ProfilePiece("pc")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc, inc: 0.1)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Cp(1030, 3000, "Kerbin", LkoSma, LkoEcc, inc: 8.0)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 3000).Build();
            Assert.Equal(ProfileBurnKind.PlaneChange, Burns(Analyze(r)).Single().BurnKind);
        }

        // catches: a Mun transfer ellipse whose Kerbin periapsis is under the surface read as a
        // descent: the encounter (an SOI change before periapsis) beats the periapsis reading.
        [Fact]
        public void Encounter_BeatsASubSurfacePeriapsis()
        {
            Recording r = new ProfilePiece("enc")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", 6050000, 0.934)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build();
            PhasePlan plan = Analyze(r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(ProfileBurnKind.Transfer, burn.BurnKind);
            Assert.Equal(ProfilePeriapsis.SubSurface, burn.After.Periapsis);
            Assert.Equal("Mun", burn.After.Encounter);
            Assert.Equal(ProfileOrbitKind.Leaving, burn.After.Kind);
            Assert.Single(Events(plan, ProfileEventKind.SoiEntry));
        }

        // ------------------------------------------------------------------ cross-body teleport
        // (todo CHEAT-TELEPORT-CROSSBODY-PROFILE-SOI-EVENT): a CrossBodyTeleport marker at a
        // space-to-space body change means the vessel was moved there; the Profile reads no SOI
        // event, no transfer and no encounter, and starts over on the new body.

        private static Recording TeleportedToMun(string id, bool marker)
        {
            Recording r = new ProfilePiece(id)
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Cp(1000, 9000, "Mun", 300000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 300000, 0.01, 9000).Build();
            if (marker)
                r.SegmentEvents.Add(CrossBodyTeleportMarker.Create(1000, "Kerbin", "Mun", TeleportCause.CheatMenu));
            return r;
        }

        // catches: a marked teleport from Kerbin orbit to a Mun orbit read as a transfer with an
        // SOI entry the vessel never flew.
        [Fact]
        public void CrossBodyTeleport_Marked_IsNoSoiEventAndNoTransfer()
        {
            PhasePlan plan = Analyze(TeleportedToMun("tp", marker: true));
            Assert.True(Kinds(plan) == "Orbit,Orbit", Trace(plan));
            Assert.Equal("Kerbin", plan.Phases[0].Body);
            Assert.Equal("Mun", plan.Phases[1].Body);
            Assert.Empty(Events(plan, ProfileEventKind.SoiEntry));
            Assert.Empty(Events(plan, ProfileEventKind.SoiExit));
        }

        // catches: the marker read where there is none: the same body change unmarked stays an
        // SOI entry (every recording made before the marker existed).
        [Fact]
        public void CrossBodyTeleport_NoMarker_StillAnSoiEntry_Unchanged()
        {
            PhasePlan plan = Analyze(TeleportedToMun("tp0", marker: false));
            Assert.Single(Events(plan, ProfileEventKind.SoiEntry));
            Assert.Contains(plan.Phases, ph => ph.Kind == ProfilePhaseKind.Transfer);
        }

        // catches: the coast before a marked teleport read as an encounter in hindsight, which
        // names the burn before it a transfer to the teleport's body.
        [Fact]
        public void CrossBodyTeleport_Marked_TheCoastBeforeIsNoEncounter()
        {
            Recording r = new ProfilePiece("tpe")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Cp(1030, 3000, "Kerbin", LkoSma + 50000, LkoEcc)
                .Cp(3000, 9000, "Mun", 300000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 300000, 0.01, 9000).Build();
            r.SegmentEvents.Add(CrossBodyTeleportMarker.Create(3000, "Kerbin", "Mun", TeleportCause.CheatMenu));
            PhasePlan plan = Analyze(r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.True(string.IsNullOrEmpty(burn.After.Encounter), Trace(plan));
            Assert.NotEqual(ProfileBurnKind.Transfer, burn.BurnKind);
            Assert.Empty(Events(plan, ProfileEventKind.SoiEntry));
            Assert.DoesNotContain(plan.Phases, ph => ph.Kind == ProfilePhaseKind.Transfer);
        }

        // catches: a burn straight after a marked teleport left in the phase of the old body
        // (the line must start over on the new body there too).
        [Fact]
        public void CrossBodyTeleport_Marked_ABurnRightAfterStartsOnTheNewBody()
        {
            Recording r = new ProfilePiece("tpb")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Mun", 100000, 100000).Engine(1000, 1009)
                .Cp(1010, 9000, "Mun", 300000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 300000, 0.01, 9000).Build();
            r.SegmentEvents.Add(CrossBodyTeleportMarker.Create(1000, "Kerbin", "Mun", TeleportCause.CheatMenu));
            PhasePlan plan = Analyze(r);
            Assert.True(plan.Phases.Count >= 2, Trace(plan));
            Assert.Equal("Kerbin", plan.Phases[0].Body);
            Assert.True(plan.Phases[0].EndUT <= 1000 + 1e-6, Trace(plan));
            Assert.All(plan.Phases.Skip(1), ph => Assert.Equal("Mun", ph.Body));
            Assert.DoesNotContain(plan.Phases, ph => ph.Kind == ProfilePhaseKind.Transfer);
            Assert.Empty(Events(plan, ProfileEventKind.SoiEntry));
        }

        // catches: a burn straight after a marked teleport read from the old body's orbit: an
        // escaping Kerbin coast teleported to the Mun opened a Transfer on the Mun (review of
        // PR 3133).
        [Fact]
        public void CrossBodyTeleport_Marked_ABurnRightAfterIsNotReadFromTheOldBodysOrbit()
        {
            Recording r = new ProfilePiece("tpx")
                .Cp(0, 1000, "Kerbin", -900000, 1.3)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Mun", 100000, 100000).Engine(1000, 1009)
                .Cp(1010, 9000, "Mun", 300000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 300000, 0.01, 9000).Build();
            r.SegmentEvents.Add(CrossBodyTeleportMarker.Create(1000, "Kerbin", "Mun", TeleportCause.CheatMenu));
            PhasePlan plan = Analyze(r);
            Assert.DoesNotContain(plan.Phases, ph => ph.Body == "Mun" && ph.Kind == ProfilePhaseKind.Transfer);
            Assert.Contains(plan.Phases, ph => ph.Body == "Mun" && ph.Kind == ProfilePhaseKind.Orbit);
            Assert.True(plan.Phases.Last().StartUT <= 1000 + 1e-6, Trace(plan));
            Assert.Empty(Events(plan, ProfileEventKind.SoiEntry));
        }

        // catches: a flyby read as an arrival (no capture between the SOI entry and exit makes
        // a Flyby sub-phase inside the transfer) and an arrival read as a flyby.
        [Fact]
        public void Flyby_VersusArrival()
        {
            Recording flyby = new ProfilePiece("fb")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Cp(9000, 20000, "Kerbin", 5000000, 0.85)
                .Ends(TerminalState.Orbiting, "Kerbin", 5000000, 0.85, 20000).Build();
            PhasePlan plan = Analyze(flyby);
            Assert.True(plan.Phases.Count(p => p.Kind == ProfilePhaseKind.Transfer) == 1, Trace(plan));
            ProfilePhase transfer = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal(ProfilePhaseKind.Flyby, transfer.SubPhases.Single().Kind);
            Assert.Equal("Mun", transfer.SubPhases.Single().Body);

            Recording arrival = new ProfilePiece("ar")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Sec(SegmentEnvironment.ExoPropulsive, 9000, 9020, "Mun", 150000, 150000).Engine(8999, 9019)
                .Cp(9020, 20000, "Mun", 350000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 350000, 0.01, 20000).Build();
            PhasePlan arrived = Analyze(arrival);
            Assert.Equal("Orbit,Transfer,Orbit", Kinds(arrived));
            Assert.Equal("Mun", arrived.Phases[1].TargetBody);
            Assert.Equal("Mun", arrived.Phases[2].Body);
            Assert.Empty(arrived.Phases[1].SubPhases);
            Assert.Equal(ProfileBurnKind.Capture, Burns(arrived).Last().BurnKind);
        }

        // catches: an SOI exit into a bound clear orbit with nothing later read as an endless
        // transfer.
        [Fact]
        public void SoiExitIntoABoundOrbit_EndsTheTransfer()
        {
            Recording r = new ProfilePiece("sx").StartsOn("Mun")
                .Cp(0, 1000, "Mun", 300000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Mun", 100000, 100000).Engine(999, 1009)
                .Cp(1010, 5000, "Mun", -900000, 1.3)
                .Cp(5000, 20000, "Kerbin", 9000000, 0.2)
                .Ends(TerminalState.Orbiting, "Kerbin", 9000000, 0.2, 20000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Transfer,Orbit", Kinds(plan));
            Assert.Equal("Kerbin", plan.Phases[2].Body);
            Assert.Equal(ProfileBurnKind.Return, Burns(plan).Single().BurnKind);
        }

        // catches: the orbit phase an SOI exit opens starting on the previous body's hyperbola
        // (a Mun flyby's "Kerbin orbit: Ap -, Pe 2,160 km then 15,396 x 521 km", 2026-11-28
        // playtest): the coast that ends at the boundary is the Mun's, not the phase's.
        [Fact]
        public void SoiExitOrbitPhase_StartsOnItsOwnBodysOrbit()
        {
            Recording flyby = new ProfilePiece("fbo")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Cp(9000, 20000, "Kerbin", 5000000, 0.85)
                .Ends(TerminalState.Orbiting, "Kerbin", 5000000, 0.85, 20000).Build();
            PhasePlan plan = Analyze(flyby);
            ProfilePhase last = plan.Phases.Last();
            Assert.True(last.Kind == ProfilePhaseKind.Orbit, Trace(plan));
            Assert.Equal("Kerbin", last.Body);
            Assert.Equal("Kerbin", last.FirstOrbit.Body);
            Assert.True(last.FirstOrbit.HasElements, Trace(plan));
            Assert.Equal(5000000, last.FirstOrbit.Elements.semiMajorAxis, 0);

            Recording sx = new ProfilePiece("sx2").StartsOn("Mun")
                .Cp(0, 1000, "Mun", 300000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Mun", 100000, 100000).Engine(999, 1009)
                .Cp(1010, 5000, "Mun", -900000, 1.3)
                .Cp(5000, 20000, "Kerbin", 9000000, 0.2)
                .Ends(TerminalState.Orbiting, "Kerbin", 9000000, 0.2, 20000).Build();
            PhasePlan back = Analyze(sx);
            Assert.Equal("Kerbin", back.Phases[2].FirstOrbit.Body);
            // The transfer keeps its cross-body ends: the Mun departure orbit, then Kerbin's.
            Assert.Equal("Mun", back.Phases[1].FirstOrbit.Body);
            Assert.Equal("Kerbin", back.Phases[1].LastOrbit.Body);
        }

        // catches: an airless descent: the burn that drops Pe below the surface starts a
        // Descent, the landing burn in the low band is named, touchdown ends it.
        [Fact]
        public void AirlessDescent_DescentBurnLandingBurnTouchdown()
        {
            Recording r = new ProfilePiece("desc").StartsOn("Mun")
                .Cp(0, 1000, "Mun", 230000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1005, "Mun", 30000, 30000).Engine(999, 1004)
                .Sec(SegmentEnvironment.ExoBallistic, 1005, 1500, "Mun", 30000, 12000)
                .Sec(SegmentEnvironment.Approach, 1500, 1600, "Mun", 12000, 3000).Engine(1540, 1595)
                .Sec(SegmentEnvironment.SurfaceStationary, 1600, 1700, "Mun", 3000, 3000)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Descent,SurfaceStay", Kinds(plan));
            List<ProfileEvent> burns = Burns(plan);
            Assert.Equal(ProfileBurnKind.Deorbit, burns[0].BurnKind);
            Assert.Equal(ProfileBurnKind.Landing, burns[1].BurnKind);
            Assert.True(burns[1].FloorBurn);
            ProfileEvent touchdown = Events(plan, ProfileEventKind.Touchdown).Single();
            Assert.Equal(3000, touchdown.SurfaceAltitude, 1);
            Assert.Same(plan.Phases[1], plan.Phases.First(p => p.Events.Contains(touchdown)));
        }

        // ------------------------------------------------------------------ evidence

        // catches: a terminal orbit taken as the orbit after a burn that happened after its
        // epoch (bdock-recorded's root carries the phasing burn's elements while later burns
        // follow).
        [Fact]
        public void TerminalOrbit_IgnoredWhenItsEpochIsBeforeTheLastBurn()
        {
            Recording r = new ProfilePiece("te")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, alt0: 80000, alt1: 95000)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.02, 500).Build();
            ProfileEvent burn = Burns(Analyze(r)).Single();
            Assert.False(burn.After.IsKnown);

            Recording late = new ProfilePiece("tl")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, alt0: 80000, alt1: 95000)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.02, 1050).Build();
            ProfileEvent after = Burns(Analyze(late)).Single();
            Assert.Equal(ProfileEvidenceTier.Stored, after.After.Tier);
        }

        // catches: a predicted checkpoint (an extrapolation, never flown) read as evidence.
        [Fact]
        public void PredictedCheckpoint_IsNeverEvidence()
        {
            Recording r = new ProfilePiece("pr")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Cp(1010, 3000, "Kerbin", 700000, 0.02, predicted: true)
                .Build();
            Assert.False(Burns(Analyze(r)).Single().After.IsKnown);
        }

        // catches: an on-rails section classified by its environment label instead of its
        // conic (a background span keeps one fixed Atmospheric label).
        [Fact]
        public void OnRailsSection_ClassifiedByItsConic_NotItsLabel()
        {
            Recording r = new ProfilePiece("or")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc, env: SegmentEnvironment.Atmospheric)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 1000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit", Kinds(plan));
            Assert.Empty(Events(plan, ProfileEventKind.AtmosphereEntry));
        }

        // catches: an altitude that held after a burn (no orbit sample) not read as an inferred
        // bound, clear orbit, and its tier lost.
        [Fact]
        public void HeldAltitude_InfersABoundClearOrbit()
        {
            Recording r = new ProfilePiece("hold").StartsOn("Mun")
                .Cp(0, 1000, "Mun", -500000, 1.7)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1020, "Mun", 140000, 140000).Engine(999, 1019)
                .Sec(SegmentEnvironment.ExoBallistic, 1020, 1200, "Mun", 140000, 140008)
                .Build();
            PhasePlan plan = Analyze(r);
            ProfileEvent capture = Burns(plan).Single();
            Assert.Equal(ProfileBurnKind.Capture, capture.BurnKind);
            Assert.Equal(ProfileEvidenceTier.Inferred, capture.After.Tier);
            Assert.Equal(140004, capture.After.HeldAltitude, 0);
            Assert.Contains(plan.Gaps, g => g.Reason == MissionPhaseAnalyzer.GapOrbitInferred);
            Assert.True(double.IsNaN(capture.SpentEstimate));
        }

        // ------------------------------------------------------------------ the burn definition

        // catches: the shared burn definition drifting: engine-off gaps up to 10 s merge, a
        // longer gap splits, an on-rails gap ends a burn, an RCS tap is dropped.
        [Fact]
        public void BurnDefinition_GapsRailsAndTaps()
        {
            Recording r = new ProfilePiece("bd")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1018)
                .Sec(SegmentEnvironment.ExoPropulsive, 1018, 1028).Engine(1017, 1027)
                .Sec(SegmentEnvironment.ExoBallistic, 1028, 1060)
                .Sec(SegmentEnvironment.ExoPropulsive, 1060, 1070).Engine(1059, 1069)
                .Cp(1070, 1080, "Kerbin", 700000, 0.02, env: SegmentEnvironment.ExoPropulsive)
                .Sec(SegmentEnvironment.ExoPropulsive, 1080, 1090).Engine(1079, 1089)
                .Sec(SegmentEnvironment.ExoBallistic, 1090, 1200)
                .Sec(SegmentEnvironment.ExoPropulsive, 1200, 1200.2)
                .Cp(1200.2, 3000, "Kerbin", 710000, 0.02)
                .Build();
            PhasePlan bdPlan = Analyze(r);
            List<ProfileEvent> burns = Burns(bdPlan);
            Assert.True(3 == burns.Count, Trace(bdPlan));
            Assert.Equal(ProfileBurnKind.OrbitChange, burns[2].BurnKind);
            Assert.Equal(999, burns[0].UT, 3);
            Assert.Equal(1027, burns[0].EndUT, 3);
            Assert.Equal(1059, burns[1].UT, 3);
            Assert.Equal(1079, burns[2].UT, 3);
        }

        // catches: an ascent firing carried across the atmosphere exit cut in two, or its
        // burn row starting on the pad (filed in Prelaunch with the whole climb's duration,
        // its Spent counted there and again in the Ascent).
        [Fact]
        public void AscentFiringAcrossTheAtmosphereExit_IsOneBurnFromTheExit()
        {
            Recording r = new ProfilePiece("ax").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 200)
                .Sec(SegmentEnvironment.ExoPropulsive, 180, 200, alt0: 70000, alt1: 75000)
                .Cp(200, 3000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 3000).Build();
            PhasePlan plan = Analyze(r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(180, burn.UT, 3);
            Assert.Equal(200, burn.EndUT, 3);
        }

        // catches: the same pad-to-space firing, with the snapshots the recorder writes,
        // counted twice: the line's Spent must be the fall in Left less the staging drop,
        // split between the Ascent (liftoff to the exit) and the burn (the exit on).
        [Fact]
        public void AscentFiringAcrossTheAtmosphereExit_SpentCountedOnce()
        {
            Recording r = new ProfilePiece("ax-dv").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Dv(0, DeltaVTrigger.Start, 4000)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 200)
                .Dv(3.98, DeltaVTrigger.BurnStart, 4000)
                .Dv(59.98, DeltaVTrigger.PreStaging, 3200)
                .Dv(61.25, DeltaVTrigger.Staging, 2700)
                .Sec(SegmentEnvironment.ExoPropulsive, 180, 200, alt0: 70000, alt1: 75000)
                .Dv(201.25, DeltaVTrigger.BurnEnd, 1500)
                .Cp(200, 3000, "Kerbin", LkoSma, LkoEcc)
                .Dv(3000, DeltaVTrigger.End, 1500)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 3000).Build();
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 60, Count = 1 },
            };
            PhasePlan plan = Analyze(anchors, r);
            ProfilePhase prelaunch = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Prelaunch);
            ProfilePhase ascent = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Ascent);
            Assert.False(prelaunch.Events.Any(e => e.Kind == ProfileEventKind.Burn), Trace(plan));
            Assert.False(ascent.Events.Any(e => e.Kind == ProfileEventKind.Burn), Trace(plan));
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(180, burn.UT, 3);
            Assert.Equal(1200, burn.SpentRecorded, 3);
            Assert.Equal(800, ascent.SpentRecorded, 3);
            Assert.Equal(500, Events(plan, ProfileEventKind.StageSeparation).Single().StagingDrop, 3);
            Assert.True(2000 == plan.SpentRecorded, Trace(plan) + " spent=" + plan.SpentRecorded);
        }

        // ------------------------------------------------------------------ drives (3.1)

        private static string Drives(PhasePlan plan)
            => string.Join(" ", plan.Phases.SelectMany(p => p.SubPhases).Where(s => s.Kind == ProfilePhaseKind.Drive)
                .Select(s => s.StartUT.ToString("F0", CultureInfo.InvariantCulture) + "-"
                    + s.EndUT.ToString("F0", CultureInfo.InvariantCulture)));

        // A rover off the runway: a drive, some seconds in the air, and a drive on.
        private static PhasePlan RoverOverABump(double air, string body = "Kerbin",
            SegmentEnvironment label = SegmentEnvironment.Atmospheric, bool powered = false)
        {
            ProfilePiece rover = new ProfilePiece("rover").Launch("Runway").StartsOn(body)
                .Sec(SegmentEnvironment.SurfaceMobile, 0, 100, body)
                .Sec(label, 100, 100 + air, body, alt0: 70, alt1: 71);
            if (powered) rover.Engine(100.5, 102);
            return Analyze(rover.Sec(SegmentEnvironment.SurfaceMobile, 100 + air, 300, body)
                .Ends(TerminalState.Landed, body).Build());
        }

        // catches (S11-G2): a rover bouncing over a bump read as a flight that cuts its drive in
        // two, and a rover that only drives with no row at all (its Prelaunch is not drawn).
        [Theory]
        [InlineData(1.0, true)]
        [InlineData(3.0, true)]
        [InlineData(3.5, false)]
        [InlineData(10.0, false)]
        public void Rover_BouncingWithNothingFiring_IsOneDriveOnTheSurface(double air, bool powered)
        {
            PhasePlan plan = RoverOverABump(air, powered: powered);
            Assert.True("SurfaceStay" == Kinds(plan), Trace(plan));
            Assert.Equal("0-300", Drives(plan));
            Assert.Equal(1, plan.GroundHops);
            Assert.Empty(Events(plan, ProfileEventKind.Liftoff));
            Assert.Empty(Events(plan, ProfileEventKind.Touchdown));
        }

        // catches: a real short hop swallowed with the bounces: one flown on an engine, or a long
        // one. It comes down over 100 m on, so it is no low hop either (LowHop_* below).
        [Theory]
        [InlineData(3.5, true)]
        [InlineData(10.5, false)]
        public void Rover_InTheAirForLonger_StillFlew(double air, bool powered)
        {
            PhasePlan plan = RoverOverABump(air, powered: powered);
            Assert.True("Prelaunch,Flight,SurfaceStay" == Kinds(plan), Trace(plan));
            Assert.Equal(0, plan.GroundHops);
            Assert.Single(Events(plan, ProfileEventKind.Liftoff));
            Assert.Single(Events(plan, ProfileEventKind.Touchdown));
            // On an airless body the recorder writes the low band's label for the same thing.
            // (The same arc is 35 m on the Mun, so there only the time makes it a flight.)
            Assert.Equal("Prelaunch,Flight,SurfaceStay", Kinds(RoverOverABump(61, "Mun", SegmentEnvironment.Approach)));
        }

        // ------------------------------------------------------------------ low hops

        // Kerbin's radius is 600 km: one metre along the ground, in degrees.
        private const double MetreDeg = 1.0 / (600000.0 * Math.PI / 180.0);

        private static List<TrajectoryPoint> Hop(double t0, double t1, double height, double metres,
            string body = "Kerbin", double ground = 70)
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
            {
                double f = i / 10.0;
                points.Add(new TrajectoryPoint
                {
                    ut = t0 + (t1 - t0) * f, altitude = ground + height * 4 * f * (1 - f), latitude = 0,
                    longitude = metres * MetreDeg * f, bodyName = body, rotation = UnityEngine.Quaternion.identity,
                });
            }
            return points;
        }

        // A lander down from orbit that stands, hops once on its engine and stands again.
        private static ProfilePiece LanderThatHops(double seconds, double height, double metres)
            => new ProfilePiece("hopper")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 69000, alt1: 70)
                .Sec(SegmentEnvironment.SurfaceStationary, 1200, 1300)
                .Points(SegmentEnvironment.Atmospheric, Hop(1300, 1300 + seconds, height, metres))
                .Sec(SegmentEnvironment.SurfaceStationary, 1300 + seconds, 2000)
                .Ends(TerminalState.Landed, "Kerbin");

        // The owner's Duna lander of 2026-12-26 hopped six times to shake a part loose: up to
        // 26.8 s, 1.7 m up and 9 m away. catches: a Touchdown / Liftoff pair for each of them.
        [Theory]
        [InlineData(26.8, 1.7, 9)]
        [InlineData(3.3, 0.1, 0)]
        [InlineData(59, 4.9, 49)]
        public void LowHop_IsPartOfTheStay(double seconds, double height, double metres)
        {
            PhasePlan plan = Analyze(LanderThatHops(seconds, height, metres).Build());
            Assert.True(Kinds(plan).EndsWith("SurfaceStay") && !Kinds(plan).Contains("Flight"), Trace(plan));
            Assert.Equal(1, plan.Phases.Count(p => p.Kind == ProfilePhaseKind.SurfaceStay));
            Assert.Equal(1, plan.GroundHops);
            Assert.Empty(Events(plan, ProfileEventKind.Liftoff));
            Assert.Single(Events(plan, ProfileEventKind.Touchdown));
        }

        // catches: a hop that went somewhere left out with the low ones.
        [Theory]
        [InlineData(61, 2, 5)]
        [InlineData(20, 5.5, 5)]
        [InlineData(20, 2, 60)]
        public void LongHighOrFarHop_StillFlew(double seconds, double height, double metres)
        {
            PhasePlan plan = Analyze(LanderThatHops(seconds, height, metres).Build());
            Assert.True(Kinds(plan).EndsWith("SurfaceStay,Flight,SurfaceStay"), Trace(plan));
            Assert.Equal(0, plan.GroundHops);
        }

        // catches: anchor-local offsets (metres in the lat / lon / alt fields) read as a height,
        // and a stretch with no body-fixed points called low.
        [Fact]
        public void RelativeHop_ReadByItsBodyFixedPoints()
        {
            PhasePlan Plan(List<TrajectoryPoint> fixedPoints, List<TrajectoryPoint> local)
            {
                Recording r = LanderThatHops(20, 2, 5).Build();
                int hop = r.TrackSections.FindIndex(s => s.startUT == 1300);
                TrackSection sec = r.TrackSections[hop];
                sec.referenceFrame = ReferenceFrame.Relative;
                sec.frames = local;
                sec.bodyFixedFrames = fixedPoints;
                r.TrackSections[hop] = sec;
                return Analyze(r);
            }
            List<TrajectoryPoint> far = Hop(1300, 1320, 400, 90000, ground: -200);
            Assert.Equal(1, Plan(Hop(1300, 1320, 2, 5), far).GroundHops);
            Assert.Equal(0, Plan(Hop(1300, 1320, 50, 5), Hop(1300, 1320, 0.1, 0, ground: 0)).GroundHops);
            Assert.Equal(0, Plan(null, Hop(1300, 1320, 0.1, 0, ground: 0)).GroundHops);
        }

        // catches: a hop's engine firing listed as a landing burn of the stay, its delta-v lost
        // from the stay and the vessel's total, or the real landing burn stretched over it.
        [Fact]
        public void LowHopFiring_NoBurnRow_SpentGoesToTheStay()
        {
            Recording r = LanderThatHops(20, 2, 5)
                .Engine(1190, 1201).Engine(1299, 1318).Engine(1330, 1340)
                .Dv(0, DeltaVTrigger.Start, 1000)
                .Dv(1190.02, DeltaVTrigger.BurnStart, 1000).Dv(1202.25, DeltaVTrigger.BurnEnd, 900)
                .Dv(1299.02, DeltaVTrigger.BurnStart, 900).Dv(1319.25, DeltaVTrigger.BurnEnd, 840)
                .Dv(1330.02, DeltaVTrigger.BurnStart, 840).Dv(1341.25, DeltaVTrigger.BurnEnd, 810)
                .Dv(2000, DeltaVTrigger.End, 810).Build();
            PhasePlan plan = Analyze(r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(1190, burn.UT, 3);
            Assert.Equal(1201, burn.EndUT, 3);
            ProfilePhase stay = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.SurfaceStay);
            Assert.Equal(90, stay.SpentRecorded, 3);
            Assert.False(stay.SpentUnknown);
            Assert.True(190 == plan.SpentRecorded, Trace(plan) + " spent=" + plan.SpentRecorded);
        }

        // catches: a relight just after the landing burn counted twice, in the landing burn's
        // figures (its end reading was withdrawn, so the next one stands for both) and the stay's.
        [Fact]
        public void HopFiringThatSharesTheLandingBurnsReading_CountedOnce()
        {
            Recording r = LanderThatHops(20, 2, 5)
                .Engine(1195, 1230).Engine(1230.8, 1236)
                .Dv(0, DeltaVTrigger.Start, 1000)
                .Dv(1195.02, DeltaVTrigger.BurnStart, 1000).Dv(1237.25, DeltaVTrigger.BurnEnd, 900)
                .Dv(2000, DeltaVTrigger.End, 900).Build();
            PhasePlan plan = Analyze(r);
            Assert.True(100 == plan.SpentRecorded, Trace(plan) + " spent=" + plan.SpentRecorded);
        }

        // catches: a hop inside a drive counted twice, in the drive under the stay and in the stay.
        [Fact]
        public void HopInsideADrive_CountedOnce()
        {
            PhasePlan plan = Analyze(new ProfilePiece("hop-rover").StartsOn("Kerbin")
                .Sec(SegmentEnvironment.SurfaceMobile, 0, 100)
                .Points(SegmentEnvironment.Atmospheric, Hop(100, 110, 2, 5))
                .Sec(SegmentEnvironment.SurfaceMobile, 110, 300)
                .Sec(SegmentEnvironment.SurfaceStationary, 300, 400)
                .Engine(99, 108)
                .Dv(0, DeltaVTrigger.Start, 1000)
                .Dv(99.02, DeltaVTrigger.BurnStart, 1000).Dv(109.25, DeltaVTrigger.BurnEnd, 940)
                .Dv(400, DeltaVTrigger.End, 940)
                .Ends(TerminalState.Landed, "Kerbin").Build());
            Assert.Equal("0-300", Drives(plan));
            Assert.True(60 == plan.SpentRecorded, Trace(plan) + " spent=" + plan.SpentRecorded);
        }

        // catches: a hop with no delta-v reading making the stay look as if it burned nothing.
        [Fact]
        public void LowHopFiring_NotMeasured_StaySpentUnknown()
        {
            Recording r = LanderThatHops(20, 2, 5).Engine(1299, 1318)
                .Dv(0, DeltaVTrigger.Start, 1000).Build();
            PhasePlan plan = Analyze(r);
            Assert.True(plan.Phases.Single(p => p.Kind == ProfilePhaseKind.SurfaceStay).SpentUnknown);
            Assert.True(plan.SpentUnknown);
        }

        // catches: a launch that only lifted a few metres and fell back left with no row, because
        // a Prelaunch is not drawn; and one that launches later losing its Prelaunch.
        [Fact]
        public void LaunchThatOnlyHops_IsAStay()
        {
            ProfilePiece Pad() => new ProfilePiece("pad-hop").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 10)
                .Points(SegmentEnvironment.Atmospheric, Hop(10, 20, 3, 1))
                .Sec(SegmentEnvironment.SurfaceStationary, 20, 60).Engine(9, 18);
            PhasePlan plan = Analyze(Pad().Ends(TerminalState.Landed, "Kerbin").Build());
            Assert.True("SurfaceStay" == Kinds(plan), Trace(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleLaunchHop, plan.Phases[0].Rule);
            plan = Analyze(Pad().Points(SegmentEnvironment.Atmospheric, Hop(60, 100, 500, 900))
                .Sec(SegmentEnvironment.SurfaceStationary, 100, 200).Ends(TerminalState.Landed, "Kerbin").Build());
            Assert.True("Prelaunch,Flight,SurfaceStay" == Kinds(plan), Trace(plan));
        }

        // A rover launched on the runway: it drives up to a partner and docks, undocks (the jolt
        // reads as air for a second), drives up to a second one and docks again.
        private static Recording[] RoverRelay()
        {
            Recording drive = new ProfilePiece("relay-0").Launch("Runway")
                .Sec(SegmentEnvironment.SurfaceMobile, 0, 60).Build();
            Recording docked = new ProfilePiece("relay-1")
                .Sec(SegmentEnvironment.SurfaceStationary, 60, 120).Build();
            Recording free = new ProfilePiece("relay-2")
                .Sec(SegmentEnvironment.Atmospheric, 120, 121.5, alt0: 66, alt1: 66)
                .Sec(SegmentEnvironment.SurfaceStationary, 121.5, 130)
                .Sec(SegmentEnvironment.SurfaceMobile, 130, 200).Build();
            free.ParentBranchPointId = "undock";
            Recording again = new ProfilePiece("relay-3")
                .Sec(SegmentEnvironment.SurfaceStationary, 200, 260)
                .Ends(TerminalState.Landed, "Kerbin").Build();
            return new[] { drive, docked, free, again };
        }

        // catches (S11-G2): the drive from the runway and the drive up to a dock without a row.
        [Fact]
        public void Rover_DrivesFromTheRunwayAndUpToADock_AreDrives()
        {
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 60, RefName = "B" },
                new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = 120, RefName = "B" },
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 200, RefName = "A" },
            };
            PhasePlan plan = Analyze(anchors, RoverRelay());
            Assert.True("SurfaceStay,Docked,SurfaceStay,Docked" == Kinds(plan), Trace(plan));
            Assert.Equal("0-60 130-200", Drives(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleLaunchDrive, plan.Phases[0].Rule);
            Assert.Equal(120, plan.Phases[2].StartUT, 6);
        }

        // catches: a launch docked on its pad that leaves no row after the undock: its Prelaunch
        // resumed there, and a Prelaunch is not drawn.
        [Fact]
        public void Launch_UndockedOnThePad_StaysOnTheSurface()
        {
            Recording r = new ProfilePiece("pad-dock").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 300)
                .Ends(TerminalState.Landed, "Kerbin").Build();
            PhasePlan plan = Analyze(new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 100, RefName = "Tanker" },
                new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = 200, RefName = "Tanker" },
            }, r);
            Assert.True("Prelaunch,Docked,SurfaceStay" == Kinds(plan), Trace(plan));
        }

        // catches: the drive rules reaching a plane or a rocket. Its takeoff rolls and its
        // landing roll are no drives, a craft that waits or creeps on its pad stays Prelaunch,
        // and a rocket lost two seconds after liftoff left the ground.
        [Fact]
        public void PlaneRollsPadWaitsAndEarlyCrashes_ReadAsBefore()
        {
            PhasePlan plane = Analyze(new ProfilePiece("plane").Launch("Runway")
                .Sec(SegmentEnvironment.SurfaceMobile, 0, 45)
                .Sec(SegmentEnvironment.Atmospheric, 45, 600, alt0: 70, alt1: 3000)
                .Sec(SegmentEnvironment.SurfaceMobile, 600, 645)
                .Sec(SegmentEnvironment.SurfaceStationary, 645, 800)
                .Sec(SegmentEnvironment.SurfaceMobile, 800, 845)
                .Sec(SegmentEnvironment.Atmospheric, 845, 1200, alt0: 70, alt1: 3000)
                .Sec(SegmentEnvironment.SurfaceStationary, 1200, 1300)
                .Ends(TerminalState.Landed, "Kerbin").Build());
            Assert.True("Prelaunch,Flight,SurfaceStay,Flight,SurfaceStay" == Kinds(plane), Trace(plane));
            Assert.Equal("", Drives(plane));

            PhasePlan pad = Analyze(new ProfilePiece("pad").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 100)
                .Sec(SegmentEnvironment.SurfaceMobile, 100, 120)
                .Ends(TerminalState.Landed, "Kerbin").Build());
            Assert.True("Prelaunch" == Kinds(pad), Trace(pad));

            PhasePlan lost = Analyze(new ProfilePiece("lost").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 7, alt0: 70, alt1: 90)
                .Ends(TerminalState.Destroyed, "Kerbin").Build());
            Assert.True("Prelaunch,Ascent" == Kinds(lost), Trace(lost));
            Assert.Equal(MissionPhaseAnalyzer.RuleAbortedAscent, lost.Phases[1].Rule);
        }

        // catches: the last two seconds of a descent read as ground because the ground follows.
        [Fact]
        public void ShortLowStretchComingFromSpace_IsNoBounce()
        {
            PhasePlan plan = Analyze(new ProfilePiece("lander").StartsOn("Mun")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 100, "Mun", alt0: 30000, alt1: 20000)
                .Sec(SegmentEnvironment.Approach, 100, 102, "Mun", alt0: 20000, alt1: 3000)
                .Sec(SegmentEnvironment.SurfaceStationary, 102, 200, "Mun")
                .Ends(TerminalState.Landed, "Mun").Build());
            Assert.Equal(0, plan.GroundHops);
            Assert.Equal(102, Events(plan, ProfileEventKind.Touchdown).Single().UT, 6);
        }

        // The rover let go by an undock, as its own line: the first label is taken at once, the
        // ground only after the recorder's debounce (half a second on Kerbin, 3 s on the Mun),
        // so half a second off the ground is recorded as 1 s and as 3.5 s of it.
        private static PhasePlan UndockedRover(string body, SegmentEnvironment label, double air, bool sampled = true)
        {
            Recording r = new ProfilePiece("partner").StartsOn(body)
                .Sec(label, 0, air, body, alt0: 3000, alt1: 3000)
                .Sec(SegmentEnvironment.SurfaceStationary, air, 100, body)
                .Ends(TerminalState.Landed, body).Build();
            r.ParentBranchPointId = "undock";
            if (!sampled)
            {
                TrackSection s = r.TrackSections[0];
                s.frames = new List<TrajectoryPoint>();
                s.minAltitude = s.maxAltitude = float.NaN;
                r.TrackSections[0] = s;
            }
            return Analyze(r);
        }

        // catches (S11-G2): the partner let go on the ground reading as a flight; a drop from a
        // height reading as none; a stretch with no sample in it taken as proof of a flight.
        [Theory]
        [InlineData("Kerbin", SegmentEnvironment.Atmospheric, 1.0, true, "SurfaceStay")]
        [InlineData("Kerbin", SegmentEnvironment.Atmospheric, 3.5, true, "SurfaceStay")]
        [InlineData("Kerbin", SegmentEnvironment.Atmospheric, 4.0, true, "Flight,SurfaceStay")]
        [InlineData("Mun", SegmentEnvironment.Approach, 3.5, true, "SurfaceStay")]
        [InlineData("Mun", SegmentEnvironment.Approach, 6.5, true, "Flight,SurfaceStay")]
        [InlineData("Kerbin", SegmentEnvironment.Atmospheric, 6.0, false, "SurfaceStay")]
        [InlineData("Kerbin", SegmentEnvironment.Atmospheric, 11.0, false, "Flight,SurfaceStay")]
        public void UndockedOnTheGround_StartsOnTheSurface(string body, SegmentEnvironment label, double air,
            bool sampled, string kinds)
        {
            PhasePlan plan = UndockedRover(body, label, air, sampled);
            Assert.True(kinds == Kinds(plan), Trace(plan));
        }

        // catches: a kerbal's jump judged by the rover's rule (the EVA rules name it).
        [Fact]
        public void KerbalJump_KeepsItsOwnRule()
        {
            PhasePlan plan = Analyze(new ProfilePiece("jump").Eva("Bob Kerman")
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 50)
                .Sec(SegmentEnvironment.Atmospheric, 50, 52, alt0: 70, alt1: 71)
                .Sec(SegmentEnvironment.SurfaceStationary, 52, 100)
                .Ends(TerminalState.Boarded, "Kerbin").Build());
            Assert.Equal("EvaSurface,JetpackFlight,EvaSurface", Kinds(plan));
            Assert.Equal(0, plan.GroundHops);
        }

        // ------------------------------------------------------------------ delta-v

        private const double KerbinMu = 3.5316e12;

        private static ProfileOrbit Stored(double sma, double ecc, double mEp, double epoch = 0)
            => MissionPhaseAnalyzer.FromSegment(new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = ecc, meanAnomalyAtEpoch = mEp, epoch = epoch,
            }, RecordingOptimizer.StockBodyFacts("Kerbin"), ProfileEvidenceTier.Stored);

        // catches: the estimate's propagation off against a vis-viva hand check (the burn at
        // apoapsis of the falling orbit, prograde, into the circle of that radius).
        [Fact]
        public void Estimate_Circularization_MatchesVisViva()
        {
            double a1 = 600000 + 40000, e1 = 0.1, rAp = a1 * (1 + e1);
            ProfileOrbit before = Stored(a1, e1, Math.PI);
            ProfileOrbit after = Stored(rAp, 0.0, Math.PI);
            double expected = Math.Sqrt(KerbinMu / rAp) - Math.Sqrt(KerbinMu * (2 / rAp - 1 / a1));
            double est = MissionPhaseAnalyzer.EstimateDeltaV(RecordingOptimizer.StockBodyFacts("Kerbin"), before, after, 0);
            Assert.Equal(expected, est, 3);
        }

        // catches: the estimate off on a Hohmann departure (at periapsis, circle to ellipse).
        [Fact]
        public void Estimate_HohmannLeg_MatchesVisViva()
        {
            double r1 = 680000, r2 = 12000000, a = 0.5 * (r1 + r2), e = (r2 - r1) / (r2 + r1);
            double expected = Math.Sqrt(KerbinMu * (2 / r1 - 1 / a)) - Math.Sqrt(KerbinMu / r1);
            double est = MissionPhaseAnalyzer.EstimateDeltaV(RecordingOptimizer.StockBodyFacts("Kerbin"),
                Stored(r1, 0, 0), Stored(a, e, 0), 0);
            Assert.Equal(expected, est, 3);
        }

        // catches: the estimate off on a capture (hyperbolic periapsis into the circle there).
        [Fact]
        public void Estimate_Capture_MatchesVisViva()
        {
            double rp = 700000, aHyp = -2000000, eHyp = 1 - rp / aHyp;
            double expected = Math.Sqrt(KerbinMu * (2 / rp - 1 / aHyp)) - Math.Sqrt(KerbinMu / rp);
            double est = MissionPhaseAnalyzer.EstimateDeltaV(RecordingOptimizer.StockBodyFacts("Kerbin"),
                Stored(aHyp, eHyp, 0), Stored(rp, 0, 0), 0);
            Assert.Equal(expected, est, 3);
        }

        // catches: a radial component dropped: a burn at the same point that turns a circle
        // into an ellipse with periapsis 90 deg away changes the velocity's direction, not only
        // its size; the expected value is built from flight-path geometry by hand.
        [Fact]
        public void Estimate_RadialCorrection_IncludesTheRadialPart()
        {
            double r = 700000, e = 0.1;
            double a = r / (1 - e * e); // p = r at true anomaly 90 deg
            // True anomaly 90 deg -> eccentric anomaly E = acos(e), mean anomaly E - e sin E.
            double ecc = Math.Acos(e);
            double m = ecc - e * Math.Sin(ecc);
            double vCirc = Math.Sqrt(KerbinMu / r);
            double h = Math.Sqrt(KerbinMu * a * (1 - e * e));
            double vTangential = h / r;
            double vRadial = KerbinMu / h * e; // e sin(nu) with nu = 90 deg
            double expected = Math.Sqrt((vTangential - vCirc) * (vTangential - vCirc) + vRadial * vRadial);
            // The circle's argument of position must match: periapsis of the ellipse sits 90 deg
            // behind the vessel, so the circle's mean anomaly is 90 deg with argPe 0 (same point).
            ProfileOrbit before = Stored(r, 0, Math.PI / 2);
            ProfileOrbit after = Stored(a, e, m);
            double est = MissionPhaseAnalyzer.EstimateDeltaV(RecordingOptimizer.StockBodyFacts("Kerbin"), before, after, 0);
            Assert.Equal(expected, est, 2);
        }

        // catches: an estimate offered on an inferred side, past the 120 s cap, or summed.
        [Fact]
        public void Estimate_RefusedOnInferredSidesAndLongBurns()
        {
            Assert.True(double.IsNaN(MissionPhaseAnalyzer.EstimateDeltaV(RecordingOptimizer.StockBodyFacts("Kerbin"),
                Stored(LkoSma, LkoEcc, 0), new ProfileOrbit { Tier = ProfileEvidenceTier.Inferred }, 0)));
            Recording r = new ProfilePiece("long")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1200).Engine(999, 1199)
                .Cp(1200, 3000, "Kerbin", 900000, 0.2)
                .Build();
            PhasePlan plan = Analyze(r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.True(double.IsNaN(burn.SpentEstimate));
            Assert.Equal(MissionPhaseAnalyzer.GapDeltaVLongBurn, burn.DeltaVGap);
            Assert.True(double.IsNaN(plan.Phases[0].SpentRecorded));
        }

        // catches: Spent / Left not read from the recorded snapshots first, a staging's dropped
        // fuel counted as spent, or the line total missing. The snapshots are the shape the
        // recorder writes: the burn start from the reading kept the tick before ignition, the
        // staging as its kept reading just before it plus the settled read 1.25 s after.
        [Fact]
        public void RecordedDeltaV_SpentLeftAndAStagingDrop()
        {
            Recording r = new ProfilePiece("dv")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.Start, 3400)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Dv(998.98, DeltaVTrigger.BurnStart, 3400)
                .Dv(1009.98, DeltaVTrigger.PreStaging, 3050)
                .Dv(1011.25, DeltaVTrigger.Staging, 2700)
                .Dv(1030.25, DeltaVTrigger.BurnEnd, 2400)
                .Cp(1030, 3000, "Kerbin", 700000, 0.02)
                .Dv(3000, DeltaVTrigger.End, 2400)
                .Build();
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 1010, Count = 2 },
            };
            PhasePlan plan = Analyze(anchors, r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.Equal(650, burn.SpentRecorded, 3);
            Assert.Equal(2400, burn.LeftRecorded, 3);
            ProfileEvent stage = Events(plan, ProfileEventKind.StageSeparation).Single();
            Assert.Equal(350, stage.StagingDrop, 3);
            Assert.Equal(2700, stage.LeftRecorded, 3);
            Assert.Equal(2400, plan.LeftAtEnd, 3);
            Assert.Equal(650, plan.SpentRecorded, 3);
        }

        private static ProfilePiece OneBurnThen(double endUT) => new ProfilePiece("idle")
            .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
            .Dv(0, DeltaVTrigger.Start, 865.5)
            .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
            .Dv(998.98, DeltaVTrigger.BurnStart, 865.5)
            .Dv(1030.25, DeltaVTrigger.BurnEnd, 858.4)
            .Cp(1030, endUT, "Kerbin", 700000, 0.02);

        // catches: "Left" reading 0 for a ship with fuel whose engine is switched off at the
        // recording's end (the stock calculation leaves an engine that is not ignited out).
        [Fact]
        public void EngineOffAtTheEnd_LeftIsTheLastReading()
        {
            PhasePlan plan = Analyze(OneBurnThen(3000).Dv(3000, DeltaVTrigger.End, 0).Build());

            Assert.Equal(858.4, plan.LeftAtEnd, 3);
            Assert.Equal(858.4, plan.Phases[plan.Phases.Count - 1].LeftAtEnd, 3);
            Assert.Equal(7.1, plan.SpentRecorded, 3);
            Assert.Equal(1, plan.EngineOffReadings);
        }

        // A dock at the very end follows the End reading, so it does not explain a zero there.
        [Fact]
        public void EngineOffAtADock_LeftIsTheLastReading()
        {
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 2999.98 },
            };
            PhasePlan plan = Analyze(anchors, OneBurnThen(3000).Dv(3000, DeltaVTrigger.End, 0).Build());

            Assert.Equal(858.4, plan.LeftAtEnd, 3);
        }

        // The mirror: a ship that burned or dropped its last fuel really has 0 left.
        [Fact]
        public void TanksBurnedEmpty_LeftStaysZero()
        {
            Recording r = new ProfilePiece("dry")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.Start, 400)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Dv(998.98, DeltaVTrigger.BurnStart, 400)
                .Dv(1030.25, DeltaVTrigger.BurnEnd, 0)
                .Cp(1030, 3000, "Kerbin", 700000, 0.02)
                .Dv(3000, DeltaVTrigger.End, 0).Build();
            PhasePlan plan = Analyze(r);

            Assert.Equal(0, plan.LeftAtEnd, 3);
            Assert.Equal(400, plan.SpentRecorded, 3);
            Assert.Equal(0, plan.EngineOffReadings);
        }

        [Fact]
        public void LastStageDropped_LeftStaysZero()
        {
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 2000, Count = 1 },
            };
            PhasePlan plan = Analyze(anchors, OneBurnThen(3000)
                .Dv(1999.98, DeltaVTrigger.PreStaging, 858.4).Dv(2001.25, DeltaVTrigger.Staging, 0)
                .Dv(3000, DeltaVTrigger.End, 0).Build());

            Assert.Equal(0, plan.LeftAtEnd, 3);
            Assert.Equal(7.1, plan.SpentRecorded, 3);
        }

        // Switched to with the engine off: the 0 is known wrong once a later reading is higher,
        // and what the ship had is not known, so the start is unknown and not 0.
        [Fact]
        public void EngineOffAtTheStart_IsUnknown_AndTheBurnIsStillRead()
        {
            Recording r = new ProfilePiece("switched-in")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.SwitchIn, 0)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Dv(998.98, DeltaVTrigger.BurnStart, 862.6)
                .Dv(1030.25, DeltaVTrigger.BurnEnd, 839.3)
                .Cp(1030, 3000, "Kerbin", 700000, 0.02)
                .Dv(3000, DeltaVTrigger.End, 0).Build();
            PhasePlan plan = Analyze(r);

            Assert.True(double.IsNaN(plan.LeftAtStart));
            Assert.Equal(839.3, plan.LeftAtEnd, 3);
            Assert.Equal(23.3, Burns(plan).Single().SpentRecorded, 3);
            Assert.Equal(2, plan.EngineOffReadings);
            Assert.Equal(0, r.DeltaVSnapshots[0].TotalVacuum);
            Assert.Equal(0, r.DeltaVSnapshots[r.DeltaVSnapshots.Count - 1].TotalVacuum);
        }

        // Only zeros and nothing to hold them against: they stay as recorded.
        [Fact]
        public void OnlyZeroReadings_StayZero()
        {
            PhasePlan plan = Analyze(new ProfilePiece("satellite").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.SwitchIn, 0).Dv(1000, DeltaVTrigger.End, 0).Build());

            Assert.Equal(0, plan.LeftAtEnd, 3);
            Assert.Equal(0, plan.EngineOffReadings);
        }

        // An ascent with two stagings, then a circularization: Left 4000 on the pad, the
        // stagings' settled reads 3000 and 1800, 1500 at the end of the climb. The ascent
        // really spent 1700 (600 to the first staging, 800 to the second, 300 after); the two
        // drops took 800 between them.
        private static ProfilePiece TwoStagingAscent(bool withPreStagingReads)
        {
            ProfilePiece piece = new ProfilePiece("two-stage").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Dv(0, DeltaVTrigger.Start, 4000)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 150)
                .Dv(3.98, DeltaVTrigger.BurnStart, 4000);
            if (withPreStagingReads) piece.Dv(59.98, DeltaVTrigger.PreStaging, 3400);
            piece.Dv(61.25, DeltaVTrigger.Staging, 3000);
            if (withPreStagingReads) piece.Dv(119.98, DeltaVTrigger.PreStaging, 2200);
            piece.Dv(121.25, DeltaVTrigger.Staging, 1800)
                .Dv(151.25, DeltaVTrigger.BurnEnd, 1500)
                .Sec(SegmentEnvironment.ExoBallistic, 180, 200, alt0: 70000, alt1: 75000)
                .Cp(200, 260, "Kerbin", FallingSma, FallingEcc)
                .Sec(SegmentEnvironment.ExoBallistic, 260, 270, alt0: 79000, alt1: 79500)
                .Sec(SegmentEnvironment.ExoPropulsive, 270, 290, alt0: 79500, alt1: 80000).Engine(269, 289)
                .Dv(268.98, DeltaVTrigger.BurnStart, 1500)
                .Dv(290.25, DeltaVTrigger.BurnEnd, 1100)
                .Sec(SegmentEnvironment.ExoBallistic, 290, 300, alt0: 80000, alt1: 80000)
                .Cp(300, 2000, "Kerbin", LkoSma, LkoEcc)
                .Dv(2000, DeltaVTrigger.End, 1100)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000);
            return piece;
        }

        private static List<ProfileAnchorInput> TwoStagings() => new List<ProfileAnchorInput>
        {
            new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 60, Count = 1 },
            new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 120, Count = 1 },
        };

        // catches: a staging drop read against the snapshot before it (minutes earlier), which
        // books the fuel burned since then as dropped: that reading gave drops of 1000 and
        // 1200 and an ascent Spent of 300 instead of 1700.
        [Fact]
        public void RecordedDeltaV_StagingDropsNeverAbsorbBurnedFuel()
        {
            PhasePlan plan = Analyze(TwoStagings(), TwoStagingAscent(withPreStagingReads: true).Build());
            List<ProfileEvent> stages = Events(plan, ProfileEventKind.StageSeparation);
            Assert.Equal(400, stages[0].StagingDrop, 3);
            Assert.Equal(400, stages[1].StagingDrop, 3);
            ProfilePhase ascent = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Ascent);
            Assert.True(Math.Abs(ascent.SpentRecorded - 1700) < 1e-6, Trace(plan) + " ascent=" + ascent.SpentRecorded);
            Assert.Equal(400, Burns(plan).Single().SpentRecorded, 3);
            Assert.Equal(2100, plan.SpentRecorded, 3);
        }

        // catches: the same ascent recorded before the recorder wrote PreStaging reads (only
        // the settled reads) given a drop from the older snapshot: the drops are unknown, the
        // ascent's Spent is unknown, and each staging names the gap.
        [Fact]
        public void RecordedDeltaV_StagingWithoutAPreStagingRead_IsUnknown()
        {
            PhasePlan plan = Analyze(TwoStagings(), TwoStagingAscent(withPreStagingReads: false).Build());
            foreach (ProfileEvent stage in Events(plan, ProfileEventKind.StageSeparation))
            {
                Assert.True(double.IsNaN(stage.StagingDrop));
                Assert.Equal(MissionPhaseAnalyzer.GapDeltaVStagingUnread, stage.DeltaVGap);
            }
            ProfilePhase ascent = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Ascent);
            Assert.True(double.IsNaN(ascent.SpentRecorded));
            Assert.Contains(plan.Gaps, g => g.Reason == MissionPhaseAnalyzer.GapDeltaVStagingUnread);
            // The circularization has no staging inside it and keeps its recorded Spent.
            Assert.Equal(400, Burns(plan).Single().SpentRecorded, 3);
        }

        // catches: a burn with a staging inside it whose drop is unknown given a recorded Spent
        // that includes the dropped fuel.
        [Fact]
        public void RecordedDeltaV_BurnWithAnUnreadStaging_HasNoRecordedSpent()
        {
            Recording r = new ProfilePiece("dv-old")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.Start, 3400)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1200).Engine(999, 1199)
                .Dv(998.98, DeltaVTrigger.BurnStart, 3400)
                .Dv(1011.25, DeltaVTrigger.Staging, 2700)
                .Dv(1200.25, DeltaVTrigger.BurnEnd, 2400)
                .Cp(1200, 3000, "Kerbin", 900000, 0.2)
                .Build();
            var anchors = new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 1010, Count = 1 },
            };
            PhasePlan plan = Analyze(anchors, r);
            ProfileEvent burn = Burns(plan).Single();
            Assert.True(double.IsNaN(burn.SpentRecorded));
            Assert.Equal(MissionPhaseAnalyzer.GapDeltaVStagingUnread, burn.DeltaVGap);
        }

        // catches (S11-G3): the vessel's total adding up only the parts whose Spent is known. The
        // same flight with the reads before its stagings spends 2100; without them the ascent is
        // unknown, and the circularization's 400 alone read as the whole flight.
        [Fact]
        public void RecordedDeltaV_AscentWithAnUnreadStaging_LeavesTheTotalUnknown()
        {
            PhasePlan plan = Analyze(TwoStagings(), TwoStagingAscent(withPreStagingReads: false).Build());
            Assert.True(double.IsNaN(plan.SpentRecorded), "total=" + plan.SpentRecorded.ToString("R", CultureInfo.InvariantCulture));
            Assert.True(plan.SpentUnknown);
            Assert.True(plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Ascent).SpentUnknown);
            // The pad wait spends nothing of its own: the ignition on it is the ascent's.
            Assert.False(plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Prelaunch).SpentUnknown);
            Assert.Equal(1100, plan.LeftAtEnd, 3);
        }

        // Two burns of one orbit phase: the first with a staging inside it (read just before the
        // drop or not), the second whole. The first spends 650, the second 200.
        private static PhasePlan TwoBurnsOneStaging(bool withPreStagingRead)
        {
            ProfilePiece piece = new ProfilePiece("two-burns")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(0, DeltaVTrigger.Start, 3400)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                .Dv(998.98, DeltaVTrigger.BurnStart, 3400);
            if (withPreStagingRead) piece.Dv(1009.98, DeltaVTrigger.PreStaging, 3050);
            piece.Dv(1011.25, DeltaVTrigger.Staging, 2700)
                .Dv(1030.25, DeltaVTrigger.BurnEnd, 2400)
                .Cp(1030, 3000, "Kerbin", 700000, 0.02)
                .Sec(SegmentEnvironment.ExoPropulsive, 3000, 3010).Engine(2999, 3009)
                .Dv(2998.98, DeltaVTrigger.BurnStart, 2400)
                .Dv(3010.25, DeltaVTrigger.BurnEnd, 2200)
                .Cp(3010, 5000, "Kerbin", 720000, 0.02)
                .Dv(5000, DeltaVTrigger.End, 2200)
                .Ends(TerminalState.Orbiting, "Kerbin", 720000, 0.02, 5000);
            return Analyze(new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 1010, Count = 1 },
            }, piece.Build());
        }

        // catches (S11-G3): a phase that adds up its burns leaving the unknown one out.
        [Fact]
        public void RecordedDeltaV_PhaseWithOneUnknownBurn_IsUnknown_AndSoIsTheTotal()
        {
            PhasePlan read = TwoBurnsOneStaging(withPreStagingRead: true);
            Assert.Equal(new[] { 650.0, 200.0 }, Burns(read).Select(b => Math.Round(b.SpentRecorded, 3)).ToArray());
            Assert.Equal(850, read.SpentRecorded, 3);
            Assert.False(read.SpentUnknown);

            PhasePlan plan = TwoBurnsOneStaging(withPreStagingRead: false);
            Assert.True(double.IsNaN(Burns(plan)[0].SpentRecorded), Trace(plan));
            Assert.Equal(200, Burns(plan)[1].SpentRecorded, 3);
            ProfilePhase orbit = plan.Phases.Single(p => p.Events.Any(e => e.Kind == ProfileEventKind.Burn));
            Assert.True(double.IsNaN(orbit.SpentRecorded), "phase=" + orbit.SpentRecorded.ToString("R", CultureInfo.InvariantCulture));
            Assert.True(orbit.SpentUnknown);
            Assert.True(double.IsNaN(plan.SpentRecorded), "total=" + plan.SpentRecorded.ToString("R", CultureInfo.InvariantCulture));
            Assert.True(plan.SpentUnknown);
        }

        // catches (S11-G3, the other way round): a part with no engine burn read as unknown, which
        // would turn nearly every total into `-`: the pad wait, the coasts, an unpowered glide and
        // an RCS trim (no engine fired; the game's figure counts no RCS) spend nothing.
        [Fact]
        public void RecordedDeltaV_PartsWithoutAnEngineBurn_NeverMakeTheTotalUnknown()
        {
            Recording r = new ProfilePiece("quiet")
                .Cp(0, 500, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 500, 505)
                .Cp(505, 1000, "Kerbin", LkoSma, LkoEcc)
                .Dv(998.98, DeltaVTrigger.BurnStart, 2400)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Dv(1010.25, DeltaVTrigger.BurnEnd, 2200)
                .Cp(1010, 3000, "Kerbin", FallingSma, FallingEcc)
                .Sec(SegmentEnvironment.Atmospheric, 3000, 3400, alt0: 70000, alt1: 100)
                .Sec(SegmentEnvironment.SurfaceStationary, 3400, 3500)
                .Dv(3500, DeltaVTrigger.End, 2200)
                .Ends(TerminalState.Landed, "Kerbin").Build();
            PhasePlan plan = Analyze(r);
            Assert.Contains(Burns(plan), b => !b.EngineTimed && double.IsNaN(b.SpentRecorded));
            Assert.Equal(200, plan.SpentRecorded, 3);
            Assert.False(plan.SpentUnknown);
        }

        // catches (S11-G3): a line with no snapshots at all (an old flight, a background vessel)
        // gaining a `-`: it has no totals, as before.
        [Fact]
        public void RecordedDeltaV_NoSnapshots_NothingIsMarkedUnknown()
        {
            PhasePlan plan = Analyze(Launch().Build());
            Assert.NotEmpty(Burns(plan));
            Assert.False(plan.SpentUnknown);
            Assert.All(plan.Phases, p => Assert.False(p.SpentUnknown));
        }

        // ------------------------------------------------------------------ maneuvers (4.8.2)

        // A transfer burn from low Kerbin orbit, a hand-flown physics coast (altitude moving,
        // so no orbit is inferred), a second firing that starts `gap` seconds after the first
        // one's engine stops, and the coast to the Mun SOI.
        private static Recording TransferWithTrim(string id, double gap)
        {
            double t = 1039 + gap;
            return new ProfilePiece(id)
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1040).Engine(999, 1039)
                .Sec(SegmentEnvironment.ExoBallistic, 1040, t + 1, alt0: 80000, alt1: 95000)
                .Sec(SegmentEnvironment.ExoPropulsive, t + 1, t + 6).Engine(t, t + 5)
                .Cp(t + 6, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build();
        }

        // catches: a transfer burn and its trim 60 s later judged one by one (the orbit between
        // them is unknown, so both read `Burn` and the Transfer waits for the SOI exit), instead
        // of as one maneuver from the orbit before the first to the encounter after the last.
        [Fact]
        public void Maneuver_TransferBurnAndTrim60s_OneTransferFromTheFirstFiring()
        {
            PhasePlan plan = Analyze(TransferWithTrim("trim60", 60));
            List<ProfileEvent> burns = Burns(plan);
            Assert.True(burns.Count == 2, Trace(plan));
            Assert.All(burns, b => Assert.Equal(ProfileBurnKind.Transfer, b.BurnKind));
            Assert.All(burns, b => Assert.Equal(MissionPhaseAnalyzer.RuleDeparture, b.Rule));
            ProfilePhase transfer = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal(999, transfer.StartUT, 3);
            Assert.Equal("Mun", transfer.TargetBody);
            Assert.Equal(1, plan.Maneuvers);
            Assert.Equal(2, plan.ManeuverBurns);
            // Each burn row keeps its own orbit after: unknown after the first firing.
            Assert.False(burns[0].After.IsKnown);
            Assert.Equal("Mun", burns[1].After.Encounter);
        }

        // catches: the gap rule drifting from the window's group row (a gap over 120 s breaks,
        // exactly 120 s still groups) or from game time.
        [Fact]
        public void Maneuver_GapOf120sGroups_121sDoesNot()
        {
            PhasePlan at120 = Analyze(TransferWithTrim("gap120", 120));
            Assert.Equal(1, at120.Maneuvers);
            Assert.All(Burns(at120), b => Assert.Equal(ProfileBurnKind.Transfer, b.BurnKind));
            Assert.Equal(999, at120.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer).StartUT, 3);

            PhasePlan at121 = Analyze(TransferWithTrim("gap121", 121));
            Assert.Equal(0, at121.Maneuvers);
            List<ProfileEvent> burns = Burns(at121);
            Assert.True(burns.Count == 2, Trace(at121));
            Assert.Equal(ProfileBurnKind.Unknown, burns[0].BurnKind);
            Assert.Equal(ProfileBurnKind.Unknown, burns[1].BurnKind);
            Assert.Equal("soi-exit", at121.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer).Rule);
        }

        // catches: a capture flown in two firings leaving the Transfer open past it (the orbit
        // between the firings is unknown), or closing it at the first firing's end.
        [Fact]
        public void Maneuver_CaptureInTwoFirings90sApart_TransferEndsAtTheSecondFiringsEnd()
        {
            Recording r = new ProfilePiece("cap2")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Sec(SegmentEnvironment.ExoPropulsive, 9000, 9020, "Mun", 150000, 150000).Engine(8999, 9019)
                .Sec(SegmentEnvironment.ExoBallistic, 9020, 9110, "Mun", 150000, 140000)
                .Sec(SegmentEnvironment.ExoPropulsive, 9110, 9120, "Mun", 140000, 140000).Engine(9109, 9119)
                .Cp(9120, 20000, "Mun", 350000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 350000, 0.01, 20000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit,Transfer,Orbit", Kinds(plan));
            Assert.Equal(9119, plan.Phases[1].EndUT, 3);
            Assert.Equal("Mun", plan.Phases[2].Body);
            List<ProfileEvent> burns = Burns(plan);
            Assert.Equal(ProfileBurnKind.Capture, burns[1].BurnKind);
            Assert.Equal(ProfileBurnKind.Capture, burns[2].BurnKind);
            Assert.Same(plan.Phases[1], plan.Phases.First(p => p.Events.Contains(burns[2])));
        }

        // Low Mun orbit, then four firings 15 to 20 s apart, the fall, the low band with a
        // landing burn, touchdown. A stage separation between the second and third firing
        // when `staging` is set.
        private static PhasePlan FourFiringDeorbit(bool staging)
        {
            Recording r = new ProfilePiece(staging ? "deorbit4s" : "deorbit4").StartsOn("Mun")
                .Cp(0, 1000, "Mun", 230000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Mun", 30000, 30000).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1030, "Mun", 30000, 29000)
                .Sec(SegmentEnvironment.ExoPropulsive, 1030, 1035, "Mun", 29000, 29000).Engine(1029, 1034)
                .Sec(SegmentEnvironment.ExoBallistic, 1035, 1050, "Mun", 29000, 28000)
                .Sec(SegmentEnvironment.ExoPropulsive, 1050, 1055, "Mun", 28000, 28000).Engine(1049, 1054)
                .Sec(SegmentEnvironment.ExoBallistic, 1055, 1070, "Mun", 28000, 27000)
                .Sec(SegmentEnvironment.ExoPropulsive, 1070, 1075, "Mun", 27000, 27000).Engine(1069, 1074)
                .Sec(SegmentEnvironment.ExoBallistic, 1075, 1500, "Mun", 27000, 12000)
                .Sec(SegmentEnvironment.Approach, 1500, 1600, "Mun", 12000, 3000).Engine(1540, 1595)
                .Sec(SegmentEnvironment.SurfaceStationary, 1600, 1700, "Mun", 3000, 3000)
                .Ends(TerminalState.Landed).Build();
            var anchors = new List<ProfileAnchorInput>();
            if (staging) anchors.Add(new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 1040, Count = 1 });
            return Analyze(anchors, r);
        }

        // catches: a deorbit flown in four firings on an airless body judged one firing at a
        // time (only the last one sees the fall, so the Descent starts at the low band), instead
        // of one maneuver whose leaving edge sits at the first firing's start, named
        // `Deorbit burn` on an airless body too (4.8.4).
        [Fact]
        public void Maneuver_DeorbitInFourFiringsAirless_DescentFromTheFirstFiring()
        {
            PhasePlan plan = FourFiringDeorbit(staging: false);
            Assert.Equal("Orbit,Descent,SurfaceStay", Kinds(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(MissionPhaseAnalyzer.RuleDeorbit, plan.Phases[1].Rule);
            List<ProfileEvent> space = Burns(plan).Where(b => !b.FloorBurn).ToList();
            Assert.Equal(4, space.Count);
            Assert.All(space, b => Assert.Equal(ProfileBurnKind.Deorbit, b.BurnKind));
            Assert.Equal(ProfileBurnKind.Landing, Burns(plan).Single(b => b.FloorBurn).BurnKind);
            Assert.Equal(1, plan.Maneuvers);
            Assert.Equal(4, plan.ManeuverBurns);
            // The window groups all four (no row between them): Deorbit burns (4).
            ProfilePhase descent = plan.Phases[1];
            Assert.Equal(4, MissionProfileBuilder.BurnRunLength(descent.Events,
                descent.Events.IndexOf(space[0]), double.PositiveInfinity, double.PositiveInfinity));
        }

        // catches: a stage separation breaking a maneuver, or the window's grouping changed to
        // follow maneuvers: the staging row still splits the group in two and both parts carry
        // the maneuver's name.
        [Fact]
        public void Maneuver_StageSeparationBetweenFirings_KeepsOneManeuverTwoGroupsOneName()
        {
            PhasePlan plan = FourFiringDeorbit(staging: true);
            Assert.Equal("Orbit,Descent,SurfaceStay", Kinds(plan));
            Assert.Equal(1, plan.Maneuvers);
            ProfilePhase descent = plan.Phases[1];
            List<ProfileEvent> space = Burns(plan).Where(b => !b.FloorBurn).ToList();
            Assert.All(space, b => Assert.Equal(ProfileBurnKind.Deorbit, b.BurnKind));
            double inf = double.PositiveInfinity;
            int first = descent.Events.IndexOf(space[0]);
            Assert.Equal(2, MissionProfileBuilder.BurnRunLength(descent.Events, first, inf, inf));
            Assert.Equal(ProfileEventKind.StageSeparation, descent.Events[first + 2].Kind);
            Assert.Equal(2, MissionProfileBuilder.BurnRunLength(descent.Events, first + 3, inf, inf));
        }

        // catches: a burn out and a burn back within two minutes read as an escape and a
        // capture (a Transfer and a second Kerbin orbit) from the on-rails coast between them:
        // the coasts inside a maneuver decide nothing.
        [Fact]
        public void Maneuver_BurnOutAndBackInsideTwoMinutes_IsOneOrbitChange()
        {
            Recording r = new ProfilePiece("outback")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009)
                .Cp(1010, 1060, "Kerbin", -2000000, 1.4)
                .Sec(SegmentEnvironment.ExoPropulsive, 1060, 1070).Engine(1059, 1069)
                .Cp(1070, 3000, "Kerbin", 700000, 0.02)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.02, 3000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Orbit", Kinds(plan));
            List<ProfileEvent> burns = Burns(plan);
            Assert.Equal(2, burns.Count);
            Assert.All(burns, b => Assert.Equal(ProfileBurnKind.OrbitChange, b.BurnKind));
            // The first burn's own row still shows the escape it flew.
            Assert.Equal(ProfileOrbitEnergy.Escaping, burns[0].After.Energy);
        }

        // catches: two firings 30 s apart with no on-rails span between them left unnamed:
        // the maneuver is named from the stored orbits outside it (here a plane change).
        [Fact]
        public void Maneuver_TwoFirings30sApartNoRailsBetween_NamedFromTheOrbitsOutside()
        {
            Recording r = new ProfilePiece("pc2")
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc, inc: 0.1)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1015).Engine(999, 1014)
                .Sec(SegmentEnvironment.ExoBallistic, 1015, 1045, alt0: 80000, alt1: 81000)
                .Sec(SegmentEnvironment.ExoPropulsive, 1045, 1060).Engine(1044, 1059)
                .Cp(1060, 3000, "Kerbin", LkoSma, LkoEcc, inc: 8.0)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 3000).Build();
            PhasePlan plan = Analyze(r);
            List<ProfileEvent> burns = Burns(plan);
            Assert.Equal(2, burns.Count);
            Assert.All(burns, b => Assert.Equal(ProfileBurnKind.PlaneChange, b.BurnKind));
            Assert.All(burns, b => Assert.Equal(ProfileEvidenceTier.Stored, b.Tier));
            Assert.False(burns[0].After.IsKnown);
            Assert.False(burns[1].Before.IsKnown);
        }

        // Two firings 30 s apart in low Kerbin orbit with `between` built into the 30 s.
        private static PhasePlan TwoFiringsWith(string id, Func<ProfilePiece, ProfilePiece> between,
            List<ProfileAnchorInput> anchors = null, string secondBody = "Kerbin")
        {
            ProfilePiece p = new ProfilePiece(id)
                .Cp(0, 1000, "Kerbin", LkoSma, LkoEcc)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010).Engine(999, 1009);
            p = between(p);
            Recording r = p
                .Sec(SegmentEnvironment.ExoPropulsive, 1040, 1050, secondBody).Engine(1039, 1049)
                .Cp(1050, 3000, secondBody, secondBody == "Kerbin" ? 700000 : 350000, 0.02)
                .Build();
            return Analyze(anchors, r);
        }

        // catches: a maneuver carried across an SOI change, a floor span, a dock or an undock,
        // or broken by a stage separation (4.8.2's break list).
        [Fact]
        public void Maneuver_BrokenBySoiFloorDockUndock_NotByAStaging()
        {
            Func<ProfilePiece, ProfilePiece> coast = p => p.Sec(SegmentEnvironment.ExoBallistic, 1010, 1040, alt0: 80000, alt1: 81000);
            Assert.Equal(1, TwoFiringsWith("plain", coast).Maneuvers);

            PhasePlan soi = TwoFiringsWith("soi", p => p
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1020, alt0: 80000, alt1: 81000)
                .Sec(SegmentEnvironment.ExoBallistic, 1020, 1040, "Mun", 2400000, 2390000), secondBody: "Mun");
            Assert.True(soi.Maneuvers == 0, Trace(soi));

            PhasePlan floor = TwoFiringsWith("floor", p => p
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1020, alt0: 72000, alt1: 70500)
                .Sec(SegmentEnvironment.Atmospheric, 1020, 1030, alt0: 69500, alt1: 69500)
                .Sec(SegmentEnvironment.ExoBallistic, 1030, 1040, alt0: 70500, alt1: 72000));
            Assert.True(floor.Maneuvers == 0, Trace(floor));

            PhasePlan dock = TwoFiringsWith("dock", coast, new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 1025, RefName = "Station" },
            });
            Assert.Equal(0, dock.Maneuvers);

            PhasePlan undock = TwoFiringsWith("undock", coast, new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = 1025, RefName = "Station" },
            });
            Assert.Equal(0, undock.Maneuvers);

            PhasePlan staged = TwoFiringsWith("staged", coast, new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.StageSeparation, UT = 1025, Count = 1 },
            });
            Assert.Equal(1, staged.Maneuvers);
            List<ProfileEvent> burns = Burns(staged);
            Assert.Equal(burns[0].BurnKind, burns[1].BurnKind);
        }

        // catches: an injection flown in two firings opening the Transfer at the first one's
        // end: an injection is an arriving edge, at the maneuver's last burn's end.
        [Fact]
        public void Maneuver_InjectionInTwoFirings_TransferFromTheLastFiringsEnd()
        {
            Recording r = new ProfilePiece("inj2").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 150)
                .Sec(SegmentEnvironment.ExoBallistic, 180, 200, alt0: 70000, alt1: 75000)
                .Sec(SegmentEnvironment.ExoPropulsive, 200, 220, alt0: 75000, alt1: 78000).Engine(199, 219)
                .Sec(SegmentEnvironment.ExoBallistic, 220, 260, alt0: 78000, alt1: 85000)
                .Sec(SegmentEnvironment.ExoPropulsive, 260, 270, alt0: 85000, alt1: 86000).Engine(259, 269)
                .Cp(270, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build();
            PhasePlan plan = Analyze(r);
            Assert.Equal("Prelaunch,Ascent,Injection,Transfer", Kinds(plan));
            Assert.Equal(269, plan.Phases[3].StartUT, 3);
            Assert.All(Burns(plan), b => Assert.Equal(ProfileBurnKind.Injection, b.BurnKind));
        }

        // Mun orbit, a departure burn out of the Mun's SOI, an on-rails clear Kerbin orbit, a
        // mid-course maneuver of `firings` burns (30 s of hand-flown coast between two), and the
        // coast into Minmus's SOI: the shape of a Mun-to-Minmus leg with a burn in Kerbin's SOI.
        private static PhasePlan LegWithMidCourse(string id, int firings)
        {
            ProfilePiece p = new ProfilePiece(id).StartsOn("Mun")
                .Cp(0, 1000, "Mun", 250000, 0.01)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1020, "Mun", 50000, 52000).Engine(999, 1019)
                .Cp(1020, 3000, "Mun", -1000000, 1.5)
                .Cp(3000, 50000, "Kerbin", 8000000, 0.4);
            if (firings == 2)
                p = p.Sec(SegmentEnvironment.ExoPropulsive, 50000, 50010, "Kerbin", 4000000, 4000100).Engine(49999, 50009)
                    .Sec(SegmentEnvironment.ExoBallistic, 50010, 50040, "Kerbin", 4000100, 4000300)
                    .Sec(SegmentEnvironment.ExoPropulsive, 50040, 50050, "Kerbin", 4000300, 4000400).Engine(50039, 50049);
            else
                p = p.Sec(SegmentEnvironment.ExoPropulsive, 50000, 50050, "Kerbin", 4000000, 4000400).Engine(49999, 50049);
            Recording r = p
                .Cp(50050, 90000, "Kerbin", 25000000, 0.6)
                .Cp(90000, 95000, "Minmus", -300000, 1.5)
                .Ends(TerminalState.Orbiting, "Minmus", -300000, 1.5, 95000).Build();
            return Analyze(r);
        }

        // catches (4.8.5 "Mun to Minmus with a large burn in Kerbin's SOI"): a large burn in the
        // parent's SOI, flown as one firing or as a maneuver of two, read as a departure that
        // splits the one Transfer in two: the visit to Kerbin has no stay (ii), so every
        // maneuver in it is a correction and the Transfer runs from the Mun to Minmus.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void Leg_MunToMinmusLargeBurnInKerbinSoi_OneTransferToMinmus(int firings)
        {
            PhasePlan plan = LegWithMidCourse("leg" + firings, firings);
            List<ProfileEvent> mid = Burns(plan).Where(b => b.UT > 40000).ToList();
            Assert.True(mid.Count == firings, Trace(plan));
            Assert.All(mid, b => Assert.Equal(ProfileBurnKind.Correction, b.BurnKind));
            Assert.All(mid, b => Assert.Equal(MissionPhaseAnalyzer.RuleCorrectionInLeg, b.Rule));
            ProfilePhase transfer = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal(999, transfer.StartUT, 3);
            Assert.Equal("Minmus", transfer.TargetBody);
            Assert.Equal(ProfileBurnKind.Transfer, Burns(plan)[0].BurnKind);
            Assert.Equal(firings == 2 ? 1 : 0, plan.Maneuvers);
        }

        // catches: the analyzer's maneuver gap drifting from the window's burn group gap
        // (4.8.2: the same number and the same comparison; the Recording module may not read
        // the Missions constant, so the two are pinned equal here).
        [Fact]
        public void ManeuverGap_EqualsTheWindowsGroupGap()
        {
            Assert.Equal(MissionStructureListBuilder.EngineRunGroupGapSeconds, MissionPhaseAnalyzer.ManeuverGapSeconds);
        }

        // ------------------------------------------------------------------ EVA lines

        // catches: EVA lines going through the orbit rules instead of their own small set.
        [Fact]
        public void EvaLines_SpaceSurfaceAndJetpack()
        {
            Recording space = new ProfilePiece("eva1", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 100).Ends(TerminalState.Boarded).Build();
            Assert.Equal("Eva", Kinds(Analyze(space)));

            Recording surface = new ProfilePiece("eva2", "Bill Kerman").Eva("Bill Kerman").StartsOn("Mun")
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 100, "Mun")
                .Sec(SegmentEnvironment.Approach, 100, 130, "Mun", 3000, 3100)
                .Sec(SegmentEnvironment.SurfaceMobile, 130, 200, "Mun")
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = Analyze(surface);
            Assert.Equal("EvaSurface,JetpackFlight,EvaSurface", Kinds(plan));
            Assert.Empty(Burns(plan));
            Assert.Empty(Events(plan, ProfileEventKind.Liftoff));
        }

        // ------------------------------------------------------------------ include set, totality

        // catches: the include set ignored: an excluded span drops the events inside it and
        // clips the phase it overlaps; a phase wholly inside it is dropped.
        [Fact]
        public void ExcludedSpan_ClipsPhasesAndDropsEvents()
        {
            var input = new VesselLineInput
            {
                LineId = "ex", LaunchBodyName = "Kerbin", BodyFacts = RecordingOptimizer.StockBodyFacts,
            };
            input.Pieces.Add(Launch().Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build());
            input.ExcludedSpans.Add(new ProfileSpan(150, 1000));
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(input);
            Assert.DoesNotContain(plan.Phases, p => p.Kind == ProfilePhaseKind.Circularization);
            Assert.Empty(Burns(plan));
            ProfilePhase ascent = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Ascent);
            Assert.True(ascent.Clipped);
            Assert.Equal(150, ascent.EndUT, 3);
            Assert.True(plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Orbit).Clipped);
            Assert.True(plan.ClippedByInclude >= 2);
            Assert.Equal(1, plan.DroppedByInclude);
        }

        // catches: an empty line crashing or claiming phases it has no sections for.
        [Fact]
        public void EmptyLine_IsAnEmptyPlanWithASectionGap()
        {
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(new VesselLineInput { LineId = "none" });
            Assert.Empty(plan.Phases);
            Assert.Contains(plan.Gaps, g => g.Reason == MissionPhaseAnalyzer.GapSectionMissing);
        }

        // catches: two pieces sharing an instant (a chain boundary) claiming the same span
        // twice; the later piece wins and the phases still tile.
        [Fact]
        public void PiecesSharingAnInstant_AreDeduplicatedByUT()
        {
            Recording a = new ProfilePiece("p1").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc).Build();
            Recording b = new ProfilePiece("p2").Cp(900, 2000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 2000).Build();
            PhasePlan plan = Analyze(a, b);
            Assert.Equal("Orbit", Kinds(plan));
            Assert.Equal(0, plan.Phases[0].StartUT, 3);
            Assert.Equal(2000, plan.Phases[0].EndUT, 3);
        }

        // catches: culture-dependent numbers in the cells (a test host under de-DE).
        [Fact]
        public void Labels_AreInvariantUnderAnotherCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("11,524 km", ProfileLabels.Distance(11524000));
                Assert.Equal("3,854 m", ProfileLabels.Distance(3854));
                Assert.Equal("1,022", ProfileLabels.DeltaV(1022.4));
                Assert.Equal("0.1\u00B0", ProfileLabels.Inclination(0.1));
                Assert.Equal("3m 52s", ProfileLabels.Duration(232.9, GameCalendar.StockKerbin));
                Assert.Equal("2h 26m", ProfileLabels.Duration(2 * 3600 + 26 * 60 + 59, GameCalendar.StockKerbin));
                Assert.Equal("4d 2h", ProfileLabels.Duration(4 * 21600 + 2 * 3600 + 5, GameCalendar.StockKerbin));
                Assert.Equal("3d 0h", ProfileLabels.Duration(3 * 21600, GameCalendar.StockKerbin));
                Assert.Equal("425d 5h", ProfileLabels.Duration(426 * 21600.0 - 1, GameCalendar.StockKerbin));
                Assert.Equal("1y 0d", ProfileLabels.Duration(426 * 21600.0, GameCalendar.StockKerbin));
                Assert.Equal("2y 371d", ProfileLabels.Duration(1223 * 21600.0 + 6678, GameCalendar.StockKerbin));
                Assert.Equal("23h 59m", ProfileLabels.Duration(86399, GameCalendar.StockEarth));
                Assert.Equal("1y 1d", ProfileLabels.Duration(366 * 86400.0 + 5, GameCalendar.StockEarth));
                Assert.Equal("Approach burns (3)", ProfileLabels.BurnLabel(ProfileBurnKind.Approach, 3));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }
    }
}
