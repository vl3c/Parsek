using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>ReStock's converters, which unfold, run and fold, and the second pivot of Sterling
    /// Systems' two-way solar panels: the pure halves.</summary>
    [Collection("Sequential")]
    public class ConverterClipAndSunTiltTests : IDisposable
    {
        public ConverterClipAndSunTiltTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private const uint Pid = 7u;

        // The lengths of ReStock's large converter, rounded.
        private static ConverterClipGhostInfo Large(bool ownFold = true, bool run = true) => new ConverterClipGhostInfo
        {
            partPersistentId = Pid,
            unfold = new ModClipGhostInfo { seconds = 2.0 },
            run = run ? new ModClipGhostInfo { seconds = 4.0 } : null,
            fold = ownFold ? new ModClipGhostInfo { seconds = 5.0 } : null,
            unfoldSeconds = 2.0,
            foldSeconds = ownFold ? 5.0 : 2.0,
            finishesFirstTurn = run,
        };

        // The small one: a glowing heater that comes on and goes off with one clip.
        private static ConverterClipGhostInfo Small() => Large(ownFold: false, run: false);

        private static string At(ConverterClipGhostInfo c, double ut)
        {
            ConverterClipStage stage = GhostPlaybackLogic.ConverterClipAt(c, ut, out double position);
            return FormattableString.Invariant($"{stage} {position:0.00}");
        }

        [Theory]
        [InlineData(50.0, "Fold 1.00")]
        [InlineData(100.0, "Unfold 0.00")]
        [InlineData(101.0, "Unfold 0.50")]
        [InlineData(102.0, "Run 0.00")]
        [InlineData(105.0, "Run 0.75")]
        [InlineData(107.0, "Run 0.25")]
        public void AConverter_Unfolds_ThenRuns(double ut, string expected)
        {
            ConverterClipGhostInfo c = Large();
            Assert.Equal("Fold 1.00", At(c, 100.0));
            if (ut >= 100.0) Assert.True(GhostPlaybackLogic.SetConverterClipActive(c, true, 100.0, snap: false));
            Assert.Equal(expected, At(c, ut));
        }

        [Theory]
        // Off in the first turn: the turn ends at 106, then it folds for 5 seconds.
        [InlineData(103.0, 105.0, "Run 0.75")]
        [InlineData(103.0, 106.0, "Fold 0.00")]
        [InlineData(103.0, 108.5, "Fold 0.50")]
        [InlineData(103.0, 200.0, "Fold 1.00")]
        // Off in a later turn: Unity ends the loop at once.
        [InlineData(111.0, 111.0, "Fold 0.00")]
        // Off while it unfolds: it folds at once.
        [InlineData(101.0, 101.0, "Fold 0.00")]
        public void AStoppedConverter_EndsItsFirstTurn_ThenFolds(double offUT, double ut, string expected)
        {
            ConverterClipGhostInfo c = Large();
            GhostPlaybackLogic.SetConverterClipActive(c, true, 100.0, snap: false);
            Assert.True(GhostPlaybackLogic.SetConverterClipActive(c, false, offUT, snap: false));
            Assert.Equal(expected, At(c, ut));
        }

        [Fact]
        public void ARestart_BeforeTheTurnIsOver_ChangesNothing_AndLaterUnfoldsAgain()
        {
            ConverterClipGhostInfo c = Large();
            GhostPlaybackLogic.SetConverterClipActive(c, true, 100.0, snap: false);
            GhostPlaybackLogic.SetConverterClipActive(c, false, 103.0, snap: false);
            GhostPlaybackLogic.SetConverterClipActive(c, true, 104.0, snap: false);
            Assert.Equal("Run 0.00", At(c, 110.0));
            GhostPlaybackLogic.SetConverterClipActive(c, false, 111.0, snap: false);
            GhostPlaybackLogic.SetConverterClipActive(c, true, 113.0, snap: false);
            Assert.Equal("Unfold 0.50", At(c, 114.0));
        }

        [Fact]
        public void WithoutAFoldClip_TheUnfoldClipRunsBack_AndTurnsRound()
        {
            ConverterClipGhostInfo c = Small();
            Assert.Equal("Unfold 0.00", At(c, 0.0));
            GhostPlaybackLogic.SetConverterClipActive(c, true, 100.0, snap: false);
            Assert.Equal("Unfold 1.00", At(c, 110.0));
            GhostPlaybackLogic.SetConverterClipActive(c, false, 110.0, snap: false);
            Assert.Equal("Unfold 0.75", At(c, 110.5));
            GhostPlaybackLogic.SetConverterClipActive(c, true, 110.5, snap: false);
            Assert.Equal("Unfold 1.00", At(c, 111.0));
            GhostPlaybackLogic.SetConverterClipActive(c, false, 200.0, snap: false);
            Assert.Equal("Unfold 0.00", At(c, 300.0));
        }

        [Fact]
        public void AConverterEvent_AtTheRecordingsStart_IsAState_AndADuplicateIsNone()
        {
            ConverterClipGhostInfo c = Large();
            var state = new GhostPlaybackState
            {
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos
                {
                    converterClips = new List<ConverterClipGhostInfo> { c },
                },
            };
            Assert.False(state.synthesizedMotionInfos.IsEmpty);
            PartEvent Edge(bool on, double ut, uint pid = Pid) => new PartEvent
            {
                partPersistentId = pid, ut = ut,
                eventType = on ? PartEventType.ConverterActivated : PartEventType.ConverterDeactivated,
            };
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyConverterEvent(state, Edge(true, 500.0), 500.0));
            // Unfolded already, and the loop counts from UT 0: 500 is 125 whole turns.
            Assert.Equal("Run 0.00", At(c, 500.0));
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, GhostPlaybackLogic.ApplyConverterEvent(state, Edge(true, 501.0), 500.0));
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyConverterEvent(state, Edge(false, 602.0), 500.0));
            Assert.Equal("Fold 0.00", At(c, 602.0));
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyConverterEvent(state, Edge(true, 700.0, pid: 8u), 500.0));

            GhostPlaybackLogic.ResetModPartMotion(state);
            Assert.False(c.active);
            Assert.Equal("Fold 1.00", At(c, 602.0));
        }

        // ------------------------------------------------------------- the two-way sun trackers

        [Theory]
        // SolarPV1 / SolarTh1: straight elevation, 5 to 85.
        [InlineData(1f, 0f, false, 0.5f, 0.8660254f, 30f)]
        [InlineData(1f, 0f, false, 1f, 0f, 85f)]
        [InlineData(1f, 0f, false, -1f, 1f, 5f)]
        // SolarPV2: the model's rest is the zenith.
        [InlineData(-1f, 90f, false, 0.5f, 0.8660254f, 60f)]
        [InlineData(-1f, 90f, false, -1f, 1f, 85f)]
        // A module that lies flat at night.
        [InlineData(-1f, 90f, true, -1f, 1f, 5f)]
        public void ThePanel_TiltsToTheSunsHeight(
            float multiplier, float offset, bool minBelowHorizon, float up, float flat, float expected)
        {
            var p = new SunPitchGhostInfo
            {
                multiplier = multiplier, offsetDegrees = offset, minBelowHorizon = minBelowHorizon,
            };
            Assert.Equal(expected, GhostPlaybackLogic.SunPitchTargetDegrees(p, up, flat), 0.001f);
        }

        [Theory]
        [InlineData(8f, false, 30f, false)]
        [InlineData(8f, false, -7f, true)]
        [InlineData(8f, false, 359f, true)]
        [InlineData(8f, true, 30f, true)]
        [InlineData(-1f, false, 170f, true)]
        public void TheTilt_WaitsForTheTurn_Once(float within, bool tilting, float error, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.SunPitchRuns(
                new SunPitchGhostInfo { startsWithinDegrees = within, tilting = tilting }, error));

        [Theory]
        [InlineData("X", 1f, 0f, 0f)]
        [InlineData(" -x ", -1f, 0f, 0f)]
        [InlineData("+Y", 0f, 1f, 0f)]
        [InlineData("-Z", 0f, 0f, -1f)]
        [InlineData("sideways", 1f, 0f, 0f)]
        [InlineData(null, 1f, 0f, 0f)]
        public void TheTiltAxis_IsTheModules(string name, float x, float y, float z)
            => Assert.Equal(new Vector3(x, y, z), GhostVisualBuilder.SunPitchAxis(name));

        // ------------------------------------------------------------- an antenna that only lights up

        [Theory]
        [InlineData("EXTENDED", 1f)]
        [InlineData("RETRACTED", 0f)]
        [InlineData("BROKEN", 0f)]
        [InlineData(null, 0f)]
        public void ADeployablesClip_RestsWhereTheSnapshotHasIt(string saved, float expected)
        {
            ConfigNode Part(string module, string key, string value)
            {
                var part = new ConfigNode("PART");
                ConfigNode m = part.AddNode("MODULE");
                m.AddValue("name", module);
                if (value != null) m.AddValue(key, value);
                return part;
            }
            var candidate = Assert.Single(GhostVisualBuilder.CollectAnimationRestCandidates(
                Part("ModuleDeployableAntenna", "animationName", "emm-mw-std"),
                Part("ModuleDeployableAntenna", "deployState", saved)));
            Assert.Equal(GhostVisualBuilder.AnimationRestModuleDeployable, candidate.moduleName);
            Assert.Equal(expected, candidate.restNormalizedTime);
        }
    }
}
