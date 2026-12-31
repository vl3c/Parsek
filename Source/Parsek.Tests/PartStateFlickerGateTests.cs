using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo WARP-FLICKER-FLOODS-RECORDING: a part state that swings back and forth is recorded as
    /// what it stands at, not as an event per physics step (<see cref="PartStateFlickerGate"/>).
    /// </summary>
    [Collection("Sequential")]
    public class PartStateFlickerGateTests : IDisposable
    {
        private const uint Pid = 1001u;
        private readonly List<string> logLines = new List<string>();
        private readonly TestSink sink = new TestSink();
        private readonly PartStateFlickerGate gate;
        private double ut = 1000.0;
        private double step = 20.0;
        private bool packed = true;

        public PartStateFlickerGateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            gate = sink.Flicker;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class TestSink : PartPollSink
        {
            private readonly List<PartEvent> events = new List<PartEvent>();
            private readonly PartStateFlickerGate flicker = new PartStateFlickerGate();
            internal override string Tag => "Recorder";
            internal override List<PartEvent> Events => events;
            internal override PartStateFlickerGate Flicker => flicker;
            internal override string EventSuffix() => "";
            internal override string DeployableBrokenSuffix(ModuleDeployablePart.DeployState ds) => "";
            internal override string DeployableNoPoseRateKey() => "";
            internal override string DeployableNoPoseNote() => "";
            internal override string LabelSuffix(string label) => "";
            internal override string VesselFirstLabelSuffix(string label) => "";
            internal override string ConverterDepartureContext(Vessel v) => "";
            internal override string ClassificationMissDetail(PartModule module) => "";
            internal override string AnimateGenericMissDetail(ModuleAnimateGeneric module) => "";
            internal override string AnimateHeatEventSuffix(float normalizedHeat, string sourceField) => "";
        }

        private PartEvent Evt(PartEventType type, float value = 0f, int module = 0, uint pid = Pid)
            => new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = type, partName = "part", value = value,
                moduleIndex = module
            };

        /// <summary>One physics step: the clock moves on, then the given event, if any, is polled.</summary>
        private bool Poll(PartEventType? type = null, float value = 0f, int module = 0, uint pid = Pid)
        {
            ut += step;
            gate.BeginPoll(packed);
            bool written = type.HasValue && sink.Write(Evt(type.Value, value, module, pid));
            gate.EndPoll(sink);
            return written;
        }

        private void Quiet(int polls)
        {
            for (int i = 0; i < polls; i++) Poll();
        }

        [Fact]
        public void RadiatorsAtTheirBalancePointInWarp_AFewEvents_ThenTheTruthWhenItSettles()
        {
            // 2026-12-31 playtest: six radiators, Hot / Medium / Cold at every step for 14 minutes.
            var levels = new Dictionary<ulong, HeatLevel>();
            float[] heat = { 1f, 0.54f, 0.29f };
            double settledUT = 0.0;
            for (int i = 0; i < 6000; i++)
            {
                ut += step;
                gate.BeginPoll(true);
                for (uint r = 0; r < 6; r++)
                {
                    PartEvent? evt = FlightRecorder.CheckAnimateHeatTransition(
                        FlightRecorder.EncodeEngineKey(Pid + r, 2), Pid + r, "radiator", heat[i % 3], levels, ut, 2);
                    if (evt.HasValue) sink.Write(evt.Value);
                }
                settledUT = ut;
                gate.EndPoll(sink);
            }

            Assert.Equal(6, gate.HoldingCount);
            Assert.InRange(sink.Events.Count, 6, 6 * 12);
            for (uint r = 0; r < 6; r++)
                Assert.Equal(PartEventType.ThermalAnimationMedium,
                    sink.Events.Last(e => e.partPersistentId == Pid + r).eventType);

            int before = sink.Events.Count;
            Quiet(PartStateFlickerGate.QuietPolls);
            Assert.Equal(0, gate.HoldingCount);
            Assert.Equal(before + 6, sink.Events.Count);
            Assert.All(sink.Events.Skip(before), e =>
            {
                Assert.Equal(PartEventType.ThermalAnimationCold, e.eventType);
                Assert.Equal(settledUT, e.ut);
            });
            Assert.Equal(6, logLines.Count(l => l.Contains("[Recorder]") && l.Contains("Part state swings back and forth")));
            Assert.Equal(6, logLines.Count(l => l.Contains("Part state settled (quiet)") && l.Contains("written=True")));
        }

        [Fact]
        public void OneWayStates_AreNeverHeld()
        {
            for (int i = 1; i <= 100; i++) Assert.True(Poll(PartEventType.ModuleClipPlayed, i / 100f));
            Assert.Equal(100, sink.Events.Count);
        }

        [Fact]
        public void HandToggledLampAt1x_IsAllRecorded()
        {
            packed = false;
            step = 0.02;
            for (int i = 0; i < 60; i++)
            {
                Assert.True(Poll(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff));
                Quiet(14); // over three clicks a second
            }
            Assert.Equal(60, sink.Events.Count);
        }

        [Fact]
        public void EngineBurnsAt1x_KeepTheirHeat()
        {
            packed = false;
            step = 0.02;
            PartEventType[] cycle =
            {
                PartEventType.ThermalAnimationMedium, PartEventType.ThermalAnimationHot,
                PartEventType.ThermalAnimationMedium, PartEventType.ThermalAnimationCold
            };
            for (int i = 0; i < 80; i++)
            {
                Assert.True(Poll(cycle[i % 4]));
                Quiet(150); // a burn of 6 s and as long a pause
            }
        }

        [Fact]
        public void RadiatorSwingingAt1x_IsHeld()
        {
            packed = false;
            step = 0.02;
            for (int i = 0; i < 600; i++)
            {
                Poll(i % 2 == 0 ? PartEventType.ThermalAnimationHot : PartEventType.ThermalAnimationMedium);
                Quiet(24);
            }
            Assert.InRange(sink.Events.Count, 1, 12);
        }

        [Fact]
        public void FlickeringLamp_StandsLit_WhicheverChangeCrossedTheLimit()
        {
            foreach (bool startOn in new[] { true, false })
            {
                sink.Events.Clear();
                gate.Clear();
                for (int i = 0; i < 41; i++)
                    Poll((i % 2 == 0) == startOn ? PartEventType.LightOn : PartEventType.LightOff);
                Assert.Equal(PartEventType.LightOn, sink.Events.Last().eventType);
                Assert.InRange(sink.Events.Count, 1, 12);
            }
        }

        [Fact]
        public void SwingStartsAgainSoonAfter_HeldAtOnce()
        {
            for (int i = 0; i < 40; i++)
                Poll(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff);
            int held = sink.Events.Count;
            for (int round = 0; round < 5; round++)
            {
                Quiet(PartStateFlickerGate.QuietPolls);
                for (int i = 0; i < 40; i++)
                    Poll(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff);
            }
            Assert.InRange(sink.Events.Count - held, 0, 5 * 4);
        }

        [Fact]
        public void HeldState_IsWrittenAtTheEndOfTheRecording()
        {
            for (int i = 0; i < 40; i++)
                Poll(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff);
            double lastUT = ut;
            Assert.Equal(PartEventType.LightOn, sink.Events.Last().eventType);
            Assert.Equal(1, gate.Finish(sink));
            Assert.Equal(PartEventType.LightOff, sink.Events.Last().eventType);
            Assert.Equal(lastUT, sink.Events.Last().ut);
            Assert.Equal(0, gate.HoldingCount);
            Assert.Equal(0, gate.Finish(sink));
        }

        [Fact]
        public void SettledState_GoesWhereItsTimeIs()
        {
            for (int i = 0; i < 40; i++)
                Poll(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff);
            Quiet(10);
            Poll(PartEventType.Destroyed, pid: 9u);
            Quiet(PartStateFlickerGate.QuietPolls);
            for (int i = 1; i < sink.Events.Count; i++)
                Assert.True(sink.Events[i - 1].ut <= sink.Events[i].ut);
            Assert.Equal(PartEventType.Destroyed, sink.Events.Last().eventType);
            Assert.Equal(PartEventType.LightOff, sink.Events[sink.Events.Count - 2].eventType);
        }

        [Fact]
        public void PartsAndModules_AreHeldEachOnItsOwn()
        {
            for (int i = 0; i < 40; i++)
                Poll(i % 2 == 0 ? PartEventType.DeployableExtended : PartEventType.DeployableRetracted, module: 1);
            Assert.True(Poll(PartEventType.DeployableRetracted, module: 2));
            Assert.True(Poll(PartEventType.DeployableRetracted, module: 1, pid: Pid + 1));
            Assert.False(Poll(PartEventType.DeployableExtended, module: 1));
        }

        [Theory]
        [InlineData(PartEventType.Decoupled)]
        [InlineData(PartEventType.ParachuteDeployed)]
        [InlineData(PartEventType.RoboticPositionSample)]
        [InlineData(PartEventType.EngineThrottle)]
        [InlineData(PartEventType.DeployableBroken)]
        [InlineData(PartEventType.ModulePoseSet)]
        public void OtherEvents_PassWhateverTheirNumber(PartEventType type)
        {
            for (int i = 0; i < 50; i++) Assert.True(Poll(type, i % 2));
        }

        [Fact]
        public void ConverterSet_ActivatedAndChangedAreOneState_AndTheSignIsNot()
        {
            // The same two sets of converters in turn, some of the changes marked by-itself.
            for (int i = 0; i < 60; i++)
                Poll(PartEventType.ConvertersChanged, (i % 2 == 0 ? 3f : 1f) * (i % 3 == 0 ? -1f : 1f));
            Assert.InRange(sink.Events.Count, 1, 12);
        }

        [Fact]
        public void ClipThatPlaysOnce_IsARunOfItsOwn()
        {
            for (int i = 0; i < 50; i++) Assert.True(Poll(PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce));
        }

        [Fact]
        public void Save_WritesWhatEachHeldPartIsIn_AndGoesOnHolding()
        {
            for (int i = 0; i < 40; i++)
                Poll(i % 2 == 0 ? PartEventType.ConverterActivated : PartEventType.ConverterDeactivated);
            Assert.Equal(1, gate.HoldingCount);
            Assert.Equal(PartEventType.ConverterActivated, sink.Events.Last().eventType);
            double lastChange = ut;

            Assert.Equal(1, gate.SettleForSave(sink));
            Assert.Equal(PartEventType.ConverterDeactivated, sink.Events.Last().eventType);
            Assert.Equal(lastChange, sink.Events.Last().ut);
            Assert.Equal(0, gate.SettleForSave(sink));

            int saved = sink.Events.Count;
            for (int i = 0; i < 400; i++)
                Poll(i % 2 == 0 ? PartEventType.ConverterActivated : PartEventType.ConverterDeactivated);
            Assert.Equal(1, gate.HoldingCount);
            Assert.InRange(sink.Events.Count - saved, 1, 4);
        }

        [Theory]
        [InlineData("split")]
        [InlineData("save")]
        public void ShipRecordedInTheBackground_EndsAtTheTruth(string how)
        {
            var rec = new Recording { RecordingId = "bg", VesselPersistentId = 77u };
            var tree = new RecordingTree { Id = "tree" };
            tree.Recordings["bg"] = rec;
            var bg = new BackgroundRecorder(tree);
            bg.InjectLoadedStateForTesting(77u, "bg");
            for (int i = 0; i < 40; i++)
            {
                ut += step;
                bg.PollChangeForTesting(77u, Evt(i % 2 == 0 ? PartEventType.LightOn : PartEventType.LightOff));
            }
            Assert.Equal(PartEventType.LightOn, rec.PartEvents.Last().eventType);

            if (how == "split") bg.CloseParentRecordingForTesting(rec, 77u, "bp", ut + 1.0, new TrajectoryPoint { ut = ut + 1.0, bodyName = "Mun" });
            else bg.CheckpointLoadedTrackSectionsForSerialization(ut + 1.0, tree);

            Assert.Equal(PartEventType.LightOff, rec.PartEvents.Last().eventType);
            Assert.Equal(ut, rec.PartEvents.Last().ut);
        }
    }
}
