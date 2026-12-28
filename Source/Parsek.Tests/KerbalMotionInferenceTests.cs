using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a kerbal did in a recording made before his motions were recorded.</summary>
    public class KerbalMotionInferenceTests
    {
        private const uint Pid = 9u;
        private const int ScienceModule = 4;
        private static readonly KerbalBodyFacts Kerbin = KerbalBodyFacts.Kerbin;
        private static readonly KerbalBodyFacts Mun = new KerbalBodyFacts { radius = 200000, gee = 0.166, temperature = 110 };
        private static readonly KerbalBodyFacts Duna = new KerbalBodyFacts { radius = 320000, gee = 0.3, atmosphere = true, temperature = 200 };

        /// <summary>A section of samples ten a second, moving north at <paramref name="speed"/>.</summary>
        private static TrackSection Section(double from, double to, SegmentEnvironment environment, double speed,
            KerbalBodyFacts body, double climb = 0, double altitude = 100, double clearance = 0.3,
            ReferenceFrame frame = ReferenceFrame.Absolute)
        {
            var frames = new List<TrajectoryPoint>();
            for (double ut = from; ut < to + 1e-6; ut += 0.1)
            {
                double moved = speed * (ut - from);
                frames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = frame == ReferenceFrame.Relative ? moved : moved / (body.radius + altitude) * 180 / Math.PI,
                    altitude = (frame == ReferenceFrame.Relative ? 0 : altitude) + climb * (ut - from),
                    recordedGroundClearance = clearance,
                    bodyName = "X",
                });
            }
            return new TrackSection { startUT = from, endUT = to, environment = environment, referenceFrame = frame, frames = frames };
        }

        private static KerbalMotionTimeline Build(KerbalBodyFacts body, List<TrackSection> sections,
            List<PartEvent> events = null, List<FlagEvent> flags = null)
            => KerbalMotionInference.Build(KerbalMotionTimeline.FromEvents(events, Pid), null, sections, events, flags,
                Pid, ScienceModule, body);

        private static EvaMotion At(KerbalMotionTimeline timeline, double ut) => timeline.Spans[timeline.IndexAt(ut)].motion;

        private static PartEvent Event(double ut, PartEventType type, int module = 0)
            => new PartEvent { ut = ut, partPersistentId = Pid, eventType = type, moduleIndex = module };

        private const SegmentEnvironment Moving = SegmentEnvironment.SurfaceMobile;
        private const SegmentEnvironment Still = SegmentEnvironment.SurfaceStationary;
        private const SegmentEnvironment Air = SegmentEnvironment.Atmospheric;

        [Fact]
        public void StandingWalkingAndRunningGoBySpeed()
        {
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection>
            {
                Section(0, 10, Still, 0, Kerbin), Section(10, 20, Moving, 0.8, Kerbin), Section(20, 30, Moving, 2.2, Kerbin),
            });
            Assert.True(t.Inferred);
            Assert.Equal(new[] { EvaMotion.Idle, EvaMotion.WalkForward, EvaMotion.Run }, t.Spans.Select(s => s.motion));
            Assert.Equal(10.0, t.Spans[1].startUT, 3);
        }

        [Fact]
        public void OnTheMunHeSkips_AndItsHopsAreNotJumps()
        {
            KerbalMotionTimeline t = Build(Mun, new List<TrackSection>
            {
                Section(0, 5, Moving, 0.9, Mun), Section(5, 7, SegmentEnvironment.Approach, 0.9, Mun, clearance: 1),
                Section(7, 12, Moving, 0.9, Mun),
            });
            Assert.Equal(EvaMotion.Bound, Assert.Single(t.Spans).motion);
        }

        [Fact]
        public void AJumpIsAJumpAFlightAndALanding()
        {
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection>
            {
                Section(0, 5, Still, 0, Kerbin), Section(5, 5.8, Air, 0, Kerbin, climb: 2, clearance: 1), Section(5.8, 10, Still, 0, Kerbin),
            });
            Assert.Equal(new[] { EvaMotion.Idle, EvaMotion.JumpStill, EvaMotion.Float, EvaMotion.LandStill, EvaMotion.Idle },
                t.Spans.Select(s => s.motion));
        }

        [Fact]
        public void HoldingStillInTheAirWithoutAJetpackIsALadder()
        {
            var climb = new List<TrackSection>
            {
                Section(0, 5, Air, 0, Kerbin, clearance: 6), Section(5, 10, Air, 0, Kerbin, climb: -0.6, clearance: 5),
                Section(10, 15, Still, 0, Kerbin),
            };
            Assert.Equal(new[] { EvaMotion.LadderIdle, EvaMotion.LadderDown, EvaMotion.Idle },
                Build(Kerbin, climb).Spans.Select(s => s.motion));

            var withJetpack = new List<PartEvent> { Event(0, PartEventType.EvaJetpackDeployed) };
            Assert.Equal(EvaMotion.Float, At(Build(Kerbin, climb, withJetpack), 3));
        }

        [Fact]
        public void AFallingKerbalIsNoLadder()
        {
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection>
            {
                Section(0, 10, Air, 0, Kerbin, climb: -40, altitude: 900, clearance: 500),
            });
            Assert.Equal(EvaMotion.Float, Assert.Single(t.Spans).motion);
        }

        [Fact]
        public void InSpaceHeHoldsTheHatchLadderUntilHeMovesOff()
        {
            const SegmentEnvironment space = SegmentEnvironment.ExoBallistic;
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection>
            {
                Section(0, 10, space, 0, Kerbin, frame: ReferenceFrame.Relative),
                Section(10, 20, space, 2, Kerbin, frame: ReferenceFrame.Relative),
                Section(20, 30, space, 0, Kerbin, frame: ReferenceFrame.Relative),
            });
            Assert.Equal(new[] { EvaMotion.LadderIdle, EvaMotion.Float }, t.Spans.Select(s => s.motion));
        }

        [Fact]
        public void InDeepWaterHeSwims_InTheShallowsHeWalks()
        {
            Assert.Equal(EvaMotion.SwimForward, At(Build(Kerbin, new List<TrackSection>
                { Section(0, 5, Moving, 0.8, Kerbin, altitude: 0, clearance: 300) }), 3));
            Assert.Equal(EvaMotion.WalkForward, At(Build(Kerbin, new List<TrackSection>
                { Section(0, 5, Moving, 0.8, Kerbin, altitude: 0, clearance: 0.4) }), 3));
        }

        [Fact]
        public void TheFlagIsPlantedBeforeItsEvent_OnceHeStandsStill()
        {
            var flags = new List<FlagEvent> { new FlagEvent { ut = 30 } };
            var sections = new List<TrackSection> { Section(0, 25, Moving, 0.8, Kerbin), Section(25, 40, Still, 0, Kerbin) };
            KerbalMotionTimeline t = Build(Kerbin, sections, null, flags);
            Assert.Equal(EvaMotion.WalkForward, At(t, 24));
            Assert.Equal(EvaMotion.PlantFlag, At(t, 26));
            Assert.Equal(EvaMotion.Idle, At(t, 31));

            flags[0] = new FlagEvent { ut = 39 };
            Assert.Equal(39 - KerbalMotionInference.PlantFlagSeconds,
                Build(Kerbin, sections, null, flags).Spans.Single(s => s.motion == EvaMotion.PlantFlag).startUT, 3);
        }

        [Theory]
        [InlineData("Kerbin", (int)EvaMotion.Golf, KerbalMotionInference.GolfSeconds)]
        [InlineData("Duna", (int)EvaMotion.Golf, KerbalMotionInference.GolfSeconds)]
        [InlineData("Mun", (int)EvaMotion.Banana, KerbalMotionInference.BananaSeconds)]
        public void TheExperimentIsTheOneThePlaceAllows_AndEndsAtItsEvent(string name, int motion, double seconds)
        {
            KerbalBodyFacts body = name == "Mun" ? Mun : name == "Duna" ? Duna : Kerbin;
            KerbalMotionTimeline t = Build(body, new List<TrackSection> { Section(0, 60, Still, 0, body) },
                new List<PartEvent> { Event(40, PartEventType.ScienceExperimentRun, ScienceModule) });
            KerbalMotionSpan span = t.Spans.Single(s => s.motion == (EvaMotion)motion);
            Assert.Equal(40 - seconds, span.startUT, 3);
            Assert.Equal(EvaMotion.Idle, At(t, 41));
        }

        [Fact]
        public void InSpaceItIsTheWingnut_AndASurfaceSampleIsNoExperiment()
        {
            var space = new List<TrackSection> { Section(0, 60, SegmentEnvironment.ExoBallistic, 0, Mun, clearance: double.NaN) };
            Assert.Equal(EvaMotion.Wingnut, At(Build(Mun, space,
                new List<PartEvent> { Event(40, PartEventType.ScienceExperimentRun, ScienceModule) }), 38));
            Assert.DoesNotContain(Build(Mun, space,
                new List<PartEvent> { Event(40, PartEventType.ScienceExperimentRun, 1) }).Spans, s => s.motion != EvaMotion.Float);
        }

        [Fact]
        public void AFallLiesLimpThenGetsUpBeforeTheRagdollEnds()
        {
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection> { Section(0, 30, Still, 0, Kerbin) },
                new List<PartEvent> { Event(10, PartEventType.EvaRagdollStarted), Event(20, PartEventType.EvaRagdollEnded) });
            Assert.Equal(EvaMotion.Ragdoll, At(t, 12));
            Assert.Equal(EvaMotion.GetUpFaceUp, At(t, 19));
            Assert.Equal(EvaMotion.Idle, At(t, 21));
        }

        [Fact]
        public void HeHangsUnderHisParachuteUntilTheGround()
        {
            KerbalMotionTimeline t = Build(Kerbin, new List<TrackSection>
            {
                Section(0, 40, Air, 0, Kerbin, climb: -5, altitude: 300, clearance: 100), Section(40, 50, Still, 0, Kerbin),
            }, new List<PartEvent> { Event(10, PartEventType.ParachuteDeployed) });
            Assert.Equal(EvaMotion.Float, At(t, 5));
            Assert.Equal(EvaMotion.Chute, At(t, 30));
            Assert.Equal(EvaMotion.Idle, At(t, 45));
        }

        [Fact]
        public void ARecordingWithoutSectionsIsReadFromItsPoints()
        {
            KerbalMotionTimeline t = KerbalMotionInference.Build(null, Section(0, 10, Moving, 0.8, Kerbin).frames, null, null, null,
                Pid, -1, Kerbin);
            Assert.Equal(EvaMotion.WalkForward, Assert.Single(t.Spans).motion);
        }

        [Fact]
        public void NoSamplesMakeNoSpans()
            => Assert.Empty(Build(Kerbin, new List<TrackSection>()).Spans);
    }
}
