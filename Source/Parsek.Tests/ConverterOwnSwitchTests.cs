using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Parsek.Patches;
using Parsek.TestCommands;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A drill whose ore ran out, or an ISRU that got too hot, is not the player's doing: the event says
    /// so (todo VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE). The converter's own step is the evidence, so a
    /// switch that nobody saw it make stays the player's.
    /// </summary>
    [Collection("Sequential")]
    public class ConverterOwnSwitchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ConverterOwnSwitchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ModuleResourceConverter Converter(bool running)
        {
            var c = Module<ModuleResourceConverter>("ModuleResourceConverter");
            c.IsActivated = running;
            return c;
        }

        /// <summary>One physics step of the converter, in which it may switch itself.</summary>
        private static void OwnStep(BaseConverter c, bool runsAfter)
        {
            bool ran = ConverterOwnSwitch.BeforeOwnStep(c);
            c.IsActivated = runsAfter;
            ConverterOwnSwitch.AfterOwnStep(c, ran);
        }

        [Fact]
        public void OnlyTheConvertersOwnStepMakesItItsOwnDoing()
        {
            ModuleResourceConverter c = Converter(true);
            OwnStep(c, true);
            Assert.False(ConverterOwnSwitch.StandsByItself(c));
            OwnStep(c, false);
            Assert.True(ConverterOwnSwitch.StandsByItself(c));
            OwnStep(c, false);
            Assert.True(ConverterOwnSwitch.StandsByItself(c));

            // The player starts it, before and after its next step, and stops it.
            c.IsActivated = true;
            Assert.False(ConverterOwnSwitch.StandsByItself(c));
            OwnStep(c, true);
            c.IsActivated = false;
            Assert.False(ConverterOwnSwitch.StandsByItself(c));

            // One that is always active comes on again by itself.
            OwnStep(c, true);
            Assert.True(ConverterOwnSwitch.StandsByItself(c));
            Assert.False(ConverterOwnSwitch.StandsByItself(null));
        }

        // catches: the player's stop hidden behind another converter of the part that stopped by itself.
        [Theory]
        [InlineData(7, 6, 1, true)]
        [InlineData(7, 4, 1, false)]
        [InlineData(1, 0, 1, true)]
        [InlineData(1, 0, 0, false)]
        [InlineData(0, 2, 2, true)]
        [InlineData(3, 3, 3, false)]
        public void EveryConverterThatChangedMustHaveSwitchedItself(int before, int now, int own, bool expected)
            => Assert.Equal(expected, ConverterSet.AllSwitchedThemselves(before, now, own));

        [Fact]
        public void ThePoll_SaysWhoSwitched()
        {
            ModuleResourceConverter a = Converter(true), b = Converter(true);
            Vessel v = MakeVessel("drill", a, b);
            var sink = new PartParityPollSink();
            var active = new HashSet<uint>();
            var known = new Dictionary<uint, int>();
            double ut = 10.0;
            PartEvent[] Poll()
            {
                sink.Events.Clear();
                PartStatePoller.PollConverters(v, active, known, ut++, sink);
                return sink.Events.ToArray();
            }
            Poll();

            a.status = "no ground contact";
            OwnStep(a, false);
            a.status = "Inactive";
            PartEvent evt = Assert.Single(Poll());
            Assert.Equal((PartEventType.ConvertersChanged, -2f), (evt.eventType, evt.value));
            Assert.True(ConverterSet.SwitchedThemselves(evt));
            OwnStep(b, false);
            evt = Assert.Single(Poll());
            Assert.Equal((PartEventType.ConverterDeactivated, -1f), (evt.eventType, evt.value));
            Assert.Equal(2, logLines.Count(l => l.Contains("Part event: Converter") && l.Contains(" by-itself")));
            Assert.Single(logLines, l => l.Contains("ConvertersChanged 'drill'")
                && l.Contains(" by-itself status='no ground contact'"));

            // The player starts both, then stops them one by one.
            a.IsActivated = b.IsActivated = true;
            evt = Assert.Single(Poll());
            Assert.Equal((PartEventType.ConverterActivated, 0f), (evt.eventType, evt.value));
            OwnStep(a, true);
            OwnStep(b, true);
            a.IsActivated = false;
            evt = Assert.Single(Poll());
            Assert.Equal((PartEventType.ConvertersChanged, 2f), (evt.eventType, evt.value));
            b.IsActivated = false;
            Assert.False(ConverterSet.SwitchedThemselves(Assert.Single(Poll())));
            Assert.Equal(2, logLines.Count(l => l.Contains(" by-itself")));
        }

        // The mark survives the save, and no other event family is read as one.
        [Fact]
        public void OnlyAConverterEventBelowZero_IsNobodysDoing()
        {
            foreach (PartEventType type in Enum.GetValues(typeof(PartEventType)))
            {
                bool converter = type.ToString().StartsWith("Converter", StringComparison.Ordinal);
                Assert.Equal(converter, ConverterSet.SwitchedThemselves(new PartEvent { eventType = type, value = -1f }));
                Assert.False(ConverterSet.SwitchedThemselves(new PartEvent { eventType = type, value = 0f }));
            }
        }

        // Harmony finds its targets by name: a wrong one fails only in the game.
        [Fact]
        public void TheTwoStockSteps_AreThere()
        {
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(BaseConverter), nameof(BaseConverter.FixedUpdate)));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(ModuleCoreHeat), "CheckCoreShutdown"));
            // A stock converter with a step of its own would escape the patch.
            foreach (Type t in new[] { typeof(ModuleResourceConverter), typeof(ModuleScienceConverter), typeof(BaseDrill),
                typeof(ModuleResourceHarvester), typeof(ModuleAsteroidDrill), typeof(ModuleCometDrill) })
                Assert.Null(AccessTools.DeclaredMethod(t, "FixedUpdate"));
        }
    }
}
