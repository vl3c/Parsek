using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// USI Nuclear Rockets' Orion and Medusa on a replayed ship (todo USI-PULSE-ENGINES-NO-BLASTS): the
    /// charges of <c>USI_PulseDrive</c>. The numbers are those of the mod's configs, release 112.0.1.
    /// </summary>
    [Collection("Sequential")]
    public class UsiPulseEngineTests : IDisposable
    {
        private const uint Pid = 100000;
        private const double Unwritten = -1.0;

        public UsiPulseEngineTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode PartConfig(string maxPulseTime, bool sail)
        {
            var part = new ConfigNode("PART");
            if (sail)
            {
                ConfigNode fold = part.AddNode("MODULE");
                fold.AddValue("name", "USIAnimation");
                fold.AddValue("animationName", "Deploy");
            }
            ConfigNode drive = part.AddNode("MODULE");
            drive.AddValue("name", "USI_PulseDrive");
            drive.AddValue("shockAnimationName", "shockAnimation");
            drive.AddValue("maxPulseTime", maxPulseTime);
            drive.AddValue("minPulseTime", "0.025");
            drive.AddValue("particleLife", "0.03");
            drive.AddValue("animationSpeed", "6");
            return part;
        }

        private static ConfigNode Orion() => PartConfig("0.500", sail: false);
        private static ConfigNode Medusa() => PartConfig("0.025", sail: true);

        private sealed class Rig
        {
            public readonly GhostPulseEngine Pulse;
            public readonly EngineGhostInfo Engine = new EngineGhostInfo { partPersistentId = Pid, pulsed = true };
            public int Charges;
            public float LitSeconds;

            public Rig(ConfigNode part, double clipSeconds, DeployableGhostInfo sail = null)
            {
                Pulse = new GhostPulseEngine
                {
                    partPersistentId = Pid, engineModuleIndex = 0, plan = Assert.Single(PulseEnginePlan.ParseAll(part)),
                    engine = Engine, sail = sail,
                    clip = new ModClipGhostInfo { kind = ModClipKind.Held, seconds = clipSeconds, writtenPosition = Unwritten },
                };
            }

            public void Run(float power, float seconds, float step)
            {
                Engine.currentPower = power;
                int frames = (int)Math.Round(seconds / step);
                for (int i = 0; i < frames; i++)
                {
                    GhostPlaybackLogic.UpdatePulseEngine(Pulse, step);
                    if (Pulse.running && Pulse.progress == 0f) Charges++;
                    if (Pulse.emitting) LitSeconds += step;
                }
            }
        }

        [Fact]
        public void TheModule_IsReadAsAnEngineThatThrowsCharges()
        {
            PulseEnginePlan orion = Assert.Single(PulseEnginePlan.ParseAll(Orion()));
            Assert.Equal("shockAnimation", orion.animationName);
            Assert.Empty(orion.effects);
            Assert.Equal(0.5f, orion.charges.idleInterval);
            Assert.Equal(0.025f, orion.charges.fullInterval);
            Assert.Equal(0.03f, orion.charges.emitSeconds);
            Assert.Equal(6f, orion.charges.clipSpeed);
            Assert.False(orion.charges.needsSail);
            Assert.True(Assert.Single(PulseEnginePlan.ParseAll(Medusa())).charges.needsSail);
            Assert.Null(PulseEnginePlan.PushedControllers(new List<PulseEnginePlan> { orion }, "any", true));
        }

        [Fact]
        public void ABareModule_KeepsTheModulesOwnDefaults()
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "USI_PulseDrive");
            PulseEnginePlan plan = Assert.Single(PulseEnginePlan.ParseAll(part));
            Assert.Equal("shockAnimation", plan.animationName);
            Assert.Equal(1f, plan.charges.Interval(0f));
            Assert.Equal(1f, plan.charges.Interval(1f));
            Assert.Equal(0.12f, plan.charges.emitSeconds);
        }

        [Theory]
        [InlineData(1f, 0.025f)]
        [InlineData(0.5f, 0.2625f)]
        [InlineData(0f, 0.5f)]
        public void TheGapBetweenCharges_FollowsTheThrottle(float throttle, float seconds)
            => Assert.InRange(Assert.Single(PulseEnginePlan.ParseAll(Orion())).charges.Interval(throttle),
                seconds - 1e-4f, seconds + 1e-4f);

        [Theory]
        [InlineData(1f / 144f)]
        [InlineData(1f / 60f)]
        [InlineData(1f / 30f)]
        [InlineData(0.2f)]
        public void AtFullThrottle_TheBlastNeverStops(float step)
        {
            var rig = new Rig(Orion(), 1.208);
            rig.Run(1f, 2f, step);
            Assert.InRange(rig.LitSeconds, 2f - step, 2f + step);
        }

        [Fact]
        public void AtLowThrottle_EachChargeFlashesByItself()
        {
            var rig = new Rig(Orion(), 1.208);
            // 0.4525 s apart: eleven of them in five seconds, each lit for 0.03 s.
            rig.Run(0.1f, 5f, 0.01f);
            Assert.InRange(rig.Charges, 11, 12);
            Assert.InRange(rig.LitSeconds / rig.Charges, 0.025f, 0.045f);
        }

        [Fact]
        public void TheEngineIsDark_BelowOnePercent_AndAfterTheShutdown()
        {
            var rig = new Rig(Orion(), 1.208);
            rig.Run(0.009f, 1f, 0.02f);
            Assert.Equal(0, rig.Charges);
            Assert.False(rig.Pulse.emitting);
            rig.Run(1f, 1f, 0.02f);
            Assert.True(rig.Pulse.emitting);
            rig.Run(0f, 0.02f, 0.02f);
            Assert.False(rig.Pulse.emitting);
        }

        [Fact]
        public void TheShockClip_RunsOutBeforeAChargeStartsItAgain()
        {
            var rig = new Rig(Orion(), 1.208);
            Assert.Equal(Unwritten, rig.Pulse.clip.writtenPosition);
            // Six times as fast, the clip takes 0.2 s while charges come every 0.03 s.
            rig.Run(1f, 0.11f, 0.01f);
            Assert.InRange(rig.Pulse.clip.writtenPosition, 0.45, 0.55);
            rig.Run(0f, 1f, 0.01f);
            Assert.Equal(1.0, rig.Pulse.clip.writtenPosition);
            Assert.Equal(0f, rig.Pulse.clipRate);
        }

        [Fact]
        public void TheMedusa_BlastsOnlyWhileItsSailIsOut()
        {
            var sail = new DeployableGhostInfo { partPersistentId = Pid };
            var rig = new Rig(Medusa(), 0.792, sail);
            rig.Run(1f, 1f, 0.02f);
            Assert.Equal(0, rig.Charges);
            Assert.Equal(Unwritten, rig.Pulse.clip.writtenPosition);

            // The mod's flag flips at the press, so it blasts while the sail still unfolds. The unfolding
            // clip has the say over the sail's shape until it is over.
            sail.currentDeployed = true;
            sail.transitionActive = true;
            rig.Run(1f, 0.5f, 0.02f);
            Assert.True(rig.Pulse.emitting);
            Assert.Equal(Unwritten, rig.Pulse.clip.writtenPosition);
            sail.transitionActive = false;
            rig.Run(1f, 0.5f, 0.02f);
            Assert.NotEqual(Unwritten, rig.Pulse.clip.writtenPosition);

            sail.currentDeployed = false;
            sail.transitionActive = true;
            rig.Pulse.clip.writtenPosition = Unwritten;
            rig.Run(1f, 0.5f, 0.02f);
            Assert.False(rig.Pulse.emitting);
            Assert.Equal(Unwritten, rig.Pulse.clip.writtenPosition);
        }

        [Fact]
        public void ALoopsNextPass_StartsDarkAndStill_AndThrowsAtOnce()
        {
            var rig = new Rig(Orion(), 1.208);
            rig.Run(0.1f, 0.05f, 0.01f);
            Assert.True(rig.Pulse.clipRate > 0f);
            GhostPlaybackLogic.RestartPulseEngine(rig.Pulse);
            Assert.False(rig.Pulse.emitting);
            Assert.False(rig.Pulse.running);
            Assert.Equal(0f, rig.Pulse.clipRate);
            Assert.Equal(1.0, rig.Pulse.clip.writtenPosition);
            int before = rig.Charges;
            rig.Run(0.1f, 0.01f, 0.01f);
            Assert.Equal(before + 1, rig.Charges);
        }

        // The pulse engines are ModuleEnginesFX, so no engine of the part owns the old part flames
        // (LegacyFxModuleIndex is -1) and the first one is asked for its model's emitters before it is left out.
        [Fact]
        public void AnEngineWithNoOldPartFlames_IsStillAskedForItsModelsEmitters()
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", "EngineFxBuilder.cs"));
            int branch = code.IndexOf("if (moduleIndex != legacyModule)", StringComparison.Ordinal);
            int pulsed = code.IndexOf("if (moduleIndex == 0 && AddPulsedModelEmitters(", StringComparison.Ordinal);
            int left = code.IndexOf("engine-legacy-handled-", StringComparison.Ordinal);
            Assert.True(branch > 0 && pulsed > branch && left > pulsed);
        }

        [Fact]
        public void TheBinder_GivesAnEngineItsSail()
        {
            var sail = new DeployableGhostInfo { partPersistentId = Pid };
            var engine = new EngineGhostInfo { partPersistentId = Pid };
            var medusa = new Rig(Medusa(), 0.792).Pulse;
            medusa.engine = null;
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { [FlightRecorder.EncodeEngineKey(Pid, 0)] = engine },
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = sail },
                waterfallPlumes = GhostWaterfallPlumes.From(
                    new List<WaterfallPlumeSet>(), new List<GhostPulseEngine> { medusa }),
            };
            GhostPlaybackLogic.BindPulseEngines(state);
            Assert.Same(engine, medusa.engine);
            Assert.Same(sail, medusa.sail);
        }
    }
}
