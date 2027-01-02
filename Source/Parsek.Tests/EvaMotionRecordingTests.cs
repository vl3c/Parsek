using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Recording a kerbal's motion changes: which stock state is which motion, when one is
    /// written, and what an optimizer's cut carries over.</summary>
    public class EvaMotionRecordingTests
    {
        private const uint Pid = 77u;

        private static EvaMotion Resolve(string state, EvaMotionReading reading = default(EvaMotionReading))
            => EvaMotionRules.Resolve(state, reading);

        [Theory]
        [InlineData("Idle (Grounded)", (int)EvaMotion.Idle)]
        [InlineData("Walk (Arcade)", (int)EvaMotion.WalkForward)]
        [InlineData("Run (Arcade)", (int)EvaMotion.Run)]
        [InlineData("Low G Bound (floating)", (int)EvaMotion.Bound)]
        [InlineData("Idle (Floating)", (int)EvaMotion.Float)]
        [InlineData("Ladder (Climb)", (int)EvaMotion.LadderUp)]
        [InlineData("Ladder (Descend)", (int)EvaMotion.LadderDown)]
        [InlineData("Clamber (P2)", (int)EvaMotion.Clamber)]
        [InlineData("Planting Flag", (int)EvaMotion.PlantFlag)]
        [InlineData("Seated (Command)", (int)EvaMotion.Seated)]
        [InlineData("Playing Golf", (int)EvaMotion.Golf)]
        [InlineData("Smashing Banana", (int)EvaMotion.Banana)]
        [InlineData("Spinning Wingnut", (int)EvaMotion.Wingnut)]
        [InlineData("A mod's own state", (int)EvaMotion.Unknown)]
        public void StockStateNames(string state, int motion) => Assert.Equal((EvaMotion)motion, Resolve(state));

        [Fact]
        public void EveryStockStateNameIsOneKerbalEvaHas()
        {
            // The names are literals of KerbalEVA.SetupFSM; a typo here would record nothing.
            string[] stock =
            {
                "Idle (Grounded)", "Idle_b (Grounded)", "Walk (Arcade)", "Walk (FPS)", "Turn to Heading", "Run (Arcade)",
                "Run (FPS)", "Low G Bound (Grounded - Arcade)", "Low G Bound (Grounded - FPS)", "Low G Bound (floating)",
                "Ragdoll", "Recover", "Jumping", "Idle (Floating)", "Landing", "Swim (Idle)", "Swim (fwd)",
                "Ladder (Acquire)", "Ladder (Idle)", "Ladder (Lean)", "Ladder (Climb)", "Ladder (Descend)",
                "Ladder (End Reached)", "Ladder (Pushoff)", "Clamber (P1)", "Clamber (P2)", "Clamber (P3)",
                "Flag-plant Terrain Acquire", "Planting Flag", "Seated (Command)", "Grappled",
                "Semi Deployed Parachute", "Fully Deployed Parachute", "Control Panel Identified", "Picking Roc Sample",
                "Entering construction mode", "Exiting construction mode", "Weld Turn to face Part", "Welding part",
                "Playing Golf", "Smashing Banana", "Spinning Wingnut",
            };
            foreach (string state in stock)
                Assert.True(Resolve(state) != EvaMotion.Unknown, state);
        }

        [Fact]
        public void WalkingByInputTellsTheFourDirectionsApart()
        {
            Assert.Equal(EvaMotion.WalkForward, Resolve("Walk (FPS)", new EvaMotionReading { inputForward = 1f }));
            Assert.Equal(EvaMotion.WalkBack, Resolve("Walk (FPS)", new EvaMotionReading { inputForward = -1f }));
            Assert.Equal(EvaMotion.StrafeRight, Resolve("Walk (FPS)", new EvaMotionReading { inputRight = 1f }));
            Assert.Equal(EvaMotion.StrafeLeft, Resolve("Run (FPS)", new EvaMotionReading { inputRight = -1f }));
            Assert.Equal(EvaMotion.Run, Resolve("Run (FPS)", new EvaMotionReading { inputForward = 1f }));
        }

        // The states G3 Magnet Boots adds: a kerbal on a ship's hull.
        [Fact]
        public void OnAHullHeStandsWalksAndJumpsAsOnTheGround()
        {
            // In orbit the ship's surface speed is no walk of his.
            var orbit = new EvaMotionReading { horizontalSpeed = 2200.0 };
            Assert.Equal(EvaMotion.Idle, Resolve("Idle (On Hull)", orbit));
            Assert.Equal(EvaMotion.JumpStill, Resolve("Jumping (On Hull)", orbit));
            orbit.walkSpeed = 0.8f;
            Assert.Equal(EvaMotion.JumpForward, Resolve("Jumping (On Hull)", orbit));

            Assert.True(EvaMotionRules.FollowsInput("Walk (On Hull)"));
            Assert.Equal(EvaMotion.WalkForward, Resolve("Walk (On Hull)", new EvaMotionReading { inputForward = 1f }));
            Assert.Equal(EvaMotion.WalkBack, Resolve("Walk (On Hull)", new EvaMotionReading { inputForward = -1f }));
            Assert.Equal(EvaMotion.StrafeLeft, Resolve("Walk (On Hull)", new EvaMotionReading { inputRight = -1f }));
        }

        [Theory]
        [InlineData(false, (int)EvaMotion.Float, (int)EvaMotion.WeldSuspended)]
        [InlineData(true, (int)EvaMotion.TurnRight, (int)EvaMotion.Weld)]
        public void WeldingInOrbitStandsOnAHullAndFloatsElsewhere(bool hull, int turn, int weld)
        {
            bool on = false;
            EvaMotion At(string state)
            {
                on = EvaMotionRules.IsOnHull(state, on);
                return Resolve(state, new EvaMotionReading { onHull = on, headingDelta = 1f });
            }

            At(hull ? "Idle (On Hull)" : "Idle (Floating)");
            At("Entering construction mode");
            At(hull ? "Walk (On Hull)" : "Idle (Floating)");
            Assert.Equal((EvaMotion)turn, At("Weld Turn to face Part"));
            Assert.Equal((EvaMotion)weld, At("Welding part"));
            // Letting go ends it.
            At("Idle (Floating)");
            Assert.Equal(EvaMotion.WeldSuspended, At("Welding part"));
        }

        [Fact]
        public void GettingUpHangsOnTheGroundAndOnTheSideHeLiesOn()
        {
            Assert.Equal(EvaMotion.Float, Resolve("Recover"));
            Assert.Equal(EvaMotion.GetUpFaceUp, Resolve("Recover", new EvaMotionReading { landedOrSplashed = true, faceUp = true }));
            Assert.Equal(EvaMotion.GetUpFaceDown, Resolve("Recover", new EvaMotionReading { landedOrSplashed = true }));
            Assert.Equal(EvaMotion.SwimUpFaceDown,
                Resolve("Recover", new EvaMotionReading { landedOrSplashed = true, splashed = true }));
        }

        [Fact]
        public void LeansNeedHalfTheStick()
        {
            Assert.Equal(EvaMotion.LadderIdle, Resolve("Ladder (Lean)", new EvaMotionReading { leanUp = 0.3f }));
            Assert.Equal(EvaMotion.LadderLeanDown, Resolve("Ladder (Lean)", new EvaMotionReading { leanUp = -1f }));
            Assert.Equal(EvaMotion.LadderLeanLeft, Resolve("Ladder (Lean)", new EvaMotionReading { leanLeft = 1f }));
            Assert.Equal(EvaMotion.ChuteLeanRight, Resolve("Fully Deployed Parachute", new EvaMotionReading { chuteRight = 1f }));
        }

        [Fact]
        public void TheFirstPollWritesTheMotionUnderWay_WithHowLongItHasRun()
        {
            var tracks = new Dictionary<uint, EvaMotionTrack>();
            PartEvent first = EvaMotionPoll.Track(Pid, "kerbalEVA", EvaMotion.PlantFlag, 3.25, 100.0, tracks).Value;
            Assert.Equal(PartEventType.EvaMotionChanged, first.eventType);
            Assert.Equal((float)(int)EvaMotion.PlantFlag, first.value);
            Assert.Equal(325, first.moduleIndex);
            Assert.Null(EvaMotionPoll.Track(Pid, "kerbalEVA", EvaMotion.PlantFlag, 3.27, 100.02, tracks));
        }

        [Fact]
        public void AFootOffTheGroundForAMomentWritesNothing()
        {
            var tracks = new Dictionary<uint, EvaMotionTrack>();
            EvaMotionPoll.Track(Pid, "k", EvaMotion.WalkForward, 0, 10.0, tracks);
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.Float, 0, 10.02, tracks));
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.Float, 0.1, 10.12, tracks));
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.WalkForward, 0, 10.14, tracks));
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.Float, 0, 10.20, tracks));
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.Float, 0.1, 10.30, tracks));
            // The one that lasts is stamped with its own start, not with the end of the wait.
            Assert.Equal(10.20, EvaMotionPoll.Track(Pid, "k", EvaMotion.Float, 0.16, 10.36, tracks).Value.ut);
        }

        [Fact]
        public void AJumpIsWrittenAtOnce_AndAnUnknownStateNever()
        {
            var tracks = new Dictionary<uint, EvaMotionTrack>();
            EvaMotionPoll.Track(Pid, "k", EvaMotion.Idle, 0, 10.0, tracks);
            PartEvent jump = EvaMotionPoll.Track(Pid, "k", EvaMotion.JumpStill, 0, 11.0, tracks).Value;
            Assert.Equal(11.0, jump.ut);
            Assert.Equal(0, jump.moduleIndex);
            Assert.Null(EvaMotionPoll.Track(Pid, "k", EvaMotion.Unknown, 0, 11.1, tracks));
        }

        [Fact]
        public void EveryMotionThatCanBeRecordedCanBeDrawn()
        {
            foreach (EvaMotion motion in Enum.GetValues(typeof(EvaMotion)))
                Assert.Equal(motion != EvaMotion.Unknown, KerbalMotionClips.Knows(motion));
        }

        [Fact]
        public void ACutSeedsTheMotionWhereTheHeadLeftIt()
        {
            var events = new List<PartEvent>
            {
                Change(100.0, EvaMotion.Idle, 0),
                Change(110.0, EvaMotion.Golf, 150),
            };
            PartEvent seed = Assert.Single(RecordingOptimizer.BuildTransientStateSeeds(events, 112.0));
            Assert.Equal(PartEventType.EvaMotionChanged, seed.eventType);
            Assert.Equal(112.0, seed.ut);
            Assert.Equal((float)(int)EvaMotion.Golf, seed.value);
            Assert.Equal(3.5, EvaMotionElapsed.Decode(seed.moduleIndex), 6);

            KerbalMotionTimeline tail = KerbalMotionTimeline.FromEvents(new List<PartEvent> { seed }, Pid);
            Assert.Equal(108.5, tail.Spans.Single().phaseUT, 6);
        }

        [Fact]
        public void FidgetsNeverHoldBackATailTrim()
        {
            Assert.True(RecordingOptimizer.IsInertPartEventForTailTrim(Change(1, EvaMotion.IdleA, 0)));
        }

        private static PartEvent Change(double ut, EvaMotion motion, int elapsed) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = "kerbalEVA", eventType = PartEventType.EvaMotionChanged,
            value = (int)motion, moduleIndex = elapsed,
        };
    }
}
