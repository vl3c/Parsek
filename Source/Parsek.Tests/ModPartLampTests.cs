using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The lamps switched by number (todo MOD-LIGHTS-ON-REPLAYS): Aviation Lights' flashing lamps and the four sides of
    /// Surface Mounted Lights' 4-way lamp, from the recorder's readings to what the ghost shows.
    /// </summary>
    [Collection("Sequential")]
    public class ModPartLampTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Nav = ModPartModuleTable.NavLightModuleName;
        private const string Side4 = ModPartModuleTable.MultiPointLightModuleName;
        private const PartEventType On = PartEventType.LightOn, Off = PartEventType.LightOff;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public ModPartLampTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class NavStub : PartModule
        {
            public int navLightSwitch;
        }

        private static PartEvent Evt(double ut, PartEventType type, int lamp, float value = 0f) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = "lamp", eventType = type, value = value, moduleIndex = lamp,
        };

        private static readonly Dictionary<uint, string> Names = new Dictionary<uint, string> { { Pid, "lamp" } };

        private static ulong Key(int lamp) => FlightRecorder.EncodeEngineKey(Pid, lamp);

        private static IEnumerable<(double, PartEventType, int, float)> Read(IEnumerable<PartEvent> events)
            => events.Select(e => (e.ut, e.eventType, e.moduleIndex, e.value));

        // ------------------------------------------------------------- recording

        // catches: an event per flash, a pattern change that is lost, and a lamp's number moving to 0.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ANavLamp_WritesOneEventPerSwitch_WithItsPattern(bool background)
        {
            var nav = Module<NavStub>(Nav);
            Vessel v = MakeVessel("lamp", nav);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            nav.navLightSwitch = 1;
            side.Poll(1020.0);
            for (int i = 1; i < 20; i++) side.Poll(1020.0 + i * 0.1);
            nav.navLightSwitch = 2;
            side.Poll(1030.0);
            nav.navLightSwitch = 0;
            side.Poll(1040.0);
            Assert.Equal(new[] { (1020.0, On, 1, 1f), (1030.0, On, 1, 2f), (1040.0, Off, 1, 0f) }, Read(side.Events()));
        }

        // Lamp 0 is the part's first ModuleLight, as in every recording made before.
        [Fact]
        public void TheSidesOfAFourWayLamp_AreNumberedByPlace_AndTheFirstStaysTheStockLamp()
        {
            ModuleLight[] sides = Enumerable.Range(0, 4).Select(_ => Module<ModuleLight>(Side4)).ToArray();
            Part part = MakeVessel("lamp", sides).parts[0];
            Assert.Equal(new[] { 2, 3, 4 }, ModPartModulePoll.LampNumbers(part));
            Assert.Equal((0, 1), (ModPartLamps.StockLampIndex(part), ModPartLamps.StockModLamp(part)));

            sides[0].isOn = sides[2].isOn = true;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Equal(new[] { Key(3) }, sets.modLamps.Keys);
            Assert.Empty(sets.lightsOn);

            Part stock = MakeVessel("lamp", Module<ModuleLight>("ModuleLight"), Module<ModuleLight>("ModuleLight")).parts[0];
            Assert.Null(ModPartModulePoll.LampNumbers(stock));
            Assert.Equal(0, ModPartLamps.StockModLamp(stock));
        }

        [Fact]
        public void ALampLitAtTheStart_IsSeeded_WithItsPattern()
        {
            var nav = Module<NavStub>(Nav);
            nav.navLightSwitch = 3;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel("lamp", nav).parts[0], sets, "Recorder");
            Assert.Equal(new[] { (1000.0, On, 1, 3f) }, Read(PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder")));
        }

        [Fact]
        public void ALampSwitchedOnRails_IsReconciledBothWays_AndTheCloneIsItsOwn()
        {
            var lit = new PartTrackingSets();
            lit.modLamps[Key(1)] = 2f;
            lit.modLamps[Key(3)] = 0f;
            var flash = new PartTrackingSets();
            flash.modLamps[Key(1)] = 1f;
            Assert.Equal(new[] { (5.0, On, 1, 2f), (5.0, On, 3, 0f) },
                Read(PartStateSeeder.EmitDiffEvents(flash, lit, Names, 5.0, "BgRecorder")));
            PartTrackingSets clone = PartStateSeeder.ClonePartTrackingSets(lit);
            lit.modLamps.Clear();
            Assert.Equal(new[] { (5.0, Off, 1, 0f), (5.0, Off, 3, 0f) },
                Read(PartStateSeeder.EmitDiffEvents(clone, lit, Names, 5.0, "BgRecorder")));
        }

        // An old recording's lamp events carry number 0; their value was never read and is not now.
        [Fact]
        public void ASplit_SeedsEachLamp_AndAStockLampAsBefore()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Evt(100, On, 0, 7f), Evt(101, On, 1, 2f), Evt(102, On, 3), Evt(110, Off, 3),
            }, 300.0);
            Assert.Equal(new[] { (300.0, On, 0, 0f), (300.0, On, 1, 2f), (300.0, Off, 3, 0f) },
                Read(seeds.OrderBy(s => s.moduleIndex)));
        }

        [Fact]
        public void TheSnapshot_ListsTheLitLamps_AndReadsAnEvaLampAsTheStockOne()
        {
            var node = new ConfigNode("PART");
            foreach (var saved in new[]
                { (Side4, "isOn", "False"), (Side4, "isOn", "True"), (Nav, "navLightSwitch", "2"), (Nav, "navLightSwitch", "0") })
            {
                ConfigNode module = node.AddNode("MODULE");
                module.AddValue("name", saved.Item1);
                module.AddValue(saved.Item2, saved.Item3);
            }
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(node);
            Assert.Equal(new[] { new KeyValuePair<int, float>(2, 0f), new KeyValuePair<int, float>(3, 2f) }, b.modLamps);
            Assert.False(b.lightOn.HasValue);

            SnapshotPartBaseline eva = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                (ModPartModuleTable.EvaLightModuleName, "isOn", "True")));
            Assert.True(eva.lightOn);
            Assert.Null(eva.modLamps);
        }

        [Fact]
        public void APromotedPart_WritesTheLampsItsRecordingDoesNotShow()
        {
            var live = new PartTrackingSets();
            live.modLamps[Key(2)] = 0f;
            live.lightsOn.Add(Pid);
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "lamp", modLamps = new List<int> { 2, 3 }, stockModLamp = 1,
                spawn = new SnapshotPartBaseline
                {
                    modLamps = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(3, 0f) },
                },
            };
            Assert.Equal(new[] { (On, 0), (On, 2), (Off, 3) },
                Promote(live, fact).OrderBy(e => e.moduleIndex).Select(e => (e.eventType, e.moduleIndex)));
            Assert.Empty(Promote(live, fact, Evt(200, On, 0), Evt(200, On, 2), Evt(200, Off, 3)));
        }

        private static List<PartEvent> Promote(PartTrackingSets live, PromotionPartFacts fact, params PartEvent[] recorded)
        {
            var events = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(live, new List<PromotionPartFacts> { fact },
                recorded.ToList(), events, 500.0, 400.0, 500.0, "Recorder");
            return events;
        }

        // ------------------------------------------------------------- the ghost

        // Decompiled UpdateMode / UpdateOnFlight of Aviation Lights 4.2.1.2, with 0.15 s lit and 1.35 s dark.
        [Theory]
        [InlineData(1f, 0.0, false)]
        [InlineData(1f, 1.30, false)]
        [InlineData(1f, 1.40, true)]
        [InlineData(1f, 1.55, false)]
        [InlineData(1f, 2.90, true)]
        [InlineData(2f, 1.40, true)]
        [InlineData(2f, 1.55, false)]
        [InlineData(2f, 1.70, true)]
        [InlineData(2f, 1.85, false)]
        [InlineData(2f, 3.20, true)]
        [InlineData(3f, 0.70, false)]
        [InlineData(3f, 0.90, true)]
        [InlineData(3f, 1.70, false)]
        [InlineData(4f, 0.0, true)]
        [InlineData(1f, -0.05, true)]
        public void APattern_StartsDark_AndRepeats(float pattern, double elapsed, bool lit)
            => Assert.Equal(lit, GhostPlaybackLogic.NavLampLit(pattern, elapsed, 0.15f, 1.35f, 0.8f));

        private static ModLampGhostInfo NavInfo() => new ModLampGhostInfo
        {
            partPersistentId = Pid, lamp = 1, savedLamp = 1, flashes = true, flashOn = 0.15f, flashOff = 1.35f, interval = 0.8f,
            glow = new ModLampGlow(),
        };

        private static ModLampGhostInfo SideInfo(int number, ModLampGlow lens) => new ModLampGhostInfo
        {
            partPersistentId = Pid, lamp = number == 1 ? 0 : number, savedLamp = number,
            brightenSpeed = 2.5f, dimSpeed = 2.5f, glow = lens,
        };

        // As the builder leaves them.
        private static GhostPlaybackState StateWith(params ModLampGhostInfo[] lamps)
        {
            GhostPlaybackLogic.ResetModLamps(lamps.ToList());
            return new GhostPlaybackState
            {
                vesselName = "Lamps",
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modLamps = lamps.ToList() },
            };
        }

        private static GhostPartEventOutcome Apply(GhostPlaybackState state, PartEvent evt)
        {
            Assert.True(GhostPlaybackLogic.TryApplyModLampEvent(state, evt, 50.0, out GhostPartEventOutcome outcome));
            return outcome;
        }

        // catches: a flash that depends on how the replay got there (frame by frame, a loop, a jump).
        [Fact]
        public void AFlash_IsTheSameHoweverTheReplayGotThere_AndSteadyInHighWarp()
        {
            ModLampGhostInfo nav = NavInfo();
            GhostPlaybackState state = StateWith(nav);
            float Shown(double ut, float warp = 1f)
            {
                GhostPlaybackLogic.UpdateModLamps(state, ut, warp);
                Assert.Equal(nav.writtenLevel, nav.glow.writtenLevel);
                return nav.writtenLevel;
            }

            Assert.Equal(0f, Shown(99.0));
            Apply(state, Evt(100.0, On, 1, 1f));
            Assert.Equal((0f, 1f, 0f), (Shown(101.0), Shown(101.4), Shown(102.0)));
            Assert.Equal((0f, 1f), (Shown(100.0 + 3000 * 1.5 + 1.0), Shown(100.0 + 3000 * 1.5 + 1.4)));
            Assert.Equal((0f, 1f, 1f), (Shown(101.0, 4f), Shown(101.0, 5f), Shown(101.0, 100000f)));

            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal((0f, 0f), (Shown(60.0), Shown(101.4, 1000f)));
            Apply(state, Evt(100.0, On, 1, 1f));
            Assert.Equal((1f, 0f), (Shown(101.4), Shown(102.0)));
            Apply(state, Evt(103.0, Off, 1));
            Assert.Equal(0f, Shown(104.4));
        }

        [Fact]
        public void FarAway_TheLightIsOff_AndTheLensGlowsOn()
        {
            ModLampGhostInfo nav = NavInfo();
            GhostPlaybackState state = StateWith(nav);
            Apply(state, Evt(50.0, On, 1, 4f));
            state.lastRenderDistance = 900.0;
            GhostPlaybackLogic.UpdateModLamps(state, 60.0, 1f);
            Assert.Equal((true, 1f), (nav.writtenEnabled, nav.glow.writtenLevel));
            state.lastRenderDistance = 1100.0;
            GhostPlaybackLogic.UpdateModLamps(state, 60.1, 1f);
            Assert.Equal((false, 1f), (nav.writtenEnabled, nav.glow.writtenLevel));
            state.lastRenderDistance = 900.0;
            GhostPlaybackLogic.UpdateModLamps(state, 60.2, 1f);
            Assert.True(nav.writtenEnabled);
            GhostPlaybackLogic.DarkenModLamps(state);
            Assert.False(nav.writtenEnabled);
            GhostPlaybackLogic.UpdateModLamps(state, 60.3, 1f);
            Assert.True(nav.writtenEnabled);
        }

        [Fact]
        public void EachSideIsSwitchedAlone_FadesAsAModuleLight_AndTheLensShowsTheLastOne()
        {
            var lens = new ModLampGlow();
            ModLampGhostInfo first = SideInfo(1, lens), second = SideInfo(2, lens);
            GhostPlaybackState state = StateWith(first, second);
            GhostPlaybackLogic.UpdateModLamps(state, 60.0, 1f);
            Assert.False(first.writtenEnabled || second.writtenEnabled);

            Assert.Equal(GhostPartEventOutcome.Applied, Apply(state, Evt(100.0, On, 0)));
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(state, Evt(100.0, On, 0, 9f)));
            GhostPlaybackLogic.UpdateModLamps(state, 100.2, 1f);
            Assert.InRange(first.writtenLevel, 0.35f, 0.45f);
            Assert.False(second.writtenEnabled);
            Apply(state, Evt(110.0, On, 2));
            Apply(state, Evt(120.0, Off, 0));
            GhostPlaybackLogic.UpdateModLamps(state, 130.0, 1f);
            Assert.Equal((false, true, 0f), (first.writtenEnabled, second.writtenEnabled, lens.writtenLevel));
        }

        [Fact]
        public void TheSnapshotsLamps_StandLit_AndARestartGoesBackToThem()
        {
            var lens = new ModLampGlow();
            ModLampGhostInfo first = SideInfo(1, lens), second = SideInfo(2, lens), third = SideInfo(3, lens);
            GhostPlaybackState state = StateWith(first, second, third);
            Assert.Equal(1, GhostPlaybackLogic.ApplyModLampBaseline(state, Pid, new SnapshotPartBaseline
            {
                modLamps = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(1, 0f) },
            }));
            for (int lap = 0; lap < 2; lap++)
            {
                GhostPlaybackLogic.UpdateModLamps(state, 60.0, 1f);
                Assert.Equal((1f, true, false, 1f),
                    (first.writtenLevel, first.writtenEnabled, second.writtenEnabled, lens.writtenLevel));
                Apply(state, Evt(100.0, Off, 0));
                Apply(state, Evt(100.0, On, 3));
                GhostPlaybackLogic.UpdateModLamps(state, 200.0, 1f);
                Assert.Equal((false, true), (first.writtenEnabled, third.writtenEnabled));
                GhostPlaybackLogic.RestartModPartMotion(state);
            }
        }

        // catches: a ghost handed to a piece whose lamps start dark that keeps the lit ones of the piece before.
        [Fact]
        public void ALaterSnapshotWithNoLampLit_LeavesNoneLit()
        {
            ModLampGhostInfo nav = NavInfo();
            GhostPlaybackState state = StateWith(nav);
            GhostPlaybackLogic.ApplyModLampBaseline(state, Pid, new SnapshotPartBaseline
            {
                modLamps = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(1, 4f) },
            });
            Assert.Equal((true, 0.0), (nav.on, nav.sinceUT));
            GhostPlaybackLogic.ForgetSpawnModLamps(state);
            Assert.False(nav.on || nav.spawnOn);
            Assert.True(double.IsNaN(nav.sinceUT));
        }

        // catches: a stock lamp's event taken by the numbered lamps, and a numbered event (its mod removed
        // since) switching the stock lamp of the part.
        [Fact]
        public void AStockLampsEvent_IsNotTaken_AndANumberedOneWithNoLampIsDropped()
        {
            Assert.False(GhostPlaybackLogic.TryApplyModLampEvent(
                new GhostPlaybackState(), Evt(100.0, On, 0, 2f), 50.0, out _));
            Assert.False(GhostPlaybackLogic.TryApplyModLampEvent(
                StateWith(NavInfo()), Evt(100.0, On, 0, 2f), 50.0, out _));
            Assert.Equal(GhostPartEventOutcome.NoFamilyState, Apply(new GhostPlaybackState(), Evt(100.0, On, 1, 2f)));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart, Apply(StateWith(NavInfo()), Evt(100.0, On, 2)));
        }

        [Theory]
        [InlineData(null, 30f)]
        [InlineData("-1", 30f)]
        [InlineData("0", 30f)]
        [InlineData("12.5", 12.5f)]
        [InlineData("NaN", 30f)]
        public void AnEvaLampsSavedRange_ReplacesTheModels_OnlyAboveZero(string saved, float expected)
        {
            var node = new ConfigNode("MODULE");
            if (saved != null) node.AddValue(GhostVisualBuilder.LightRangeOverrideKey, saved);
            Assert.Equal(expected, GhostVisualBuilder.ResolveLightOverride(node, GhostVisualBuilder.LightRangeOverrideKey, 30f));
            Assert.Equal(30f, GhostVisualBuilder.ResolveLightOverride(null, GhostVisualBuilder.LightRangeOverrideKey, 30f));
        }

        private sealed class NavConfig
        {
            public Vector3 Color = new Vector3(1f, 0.7f, 0.07f);
            public float FlashOn = 0.15f;
        }

        [Fact]
        public void ANavLampsEditorSettings_ComeFromTheShip_ElseThePart()
        {
            var node = new ConfigNode("MODULE");
            var part = new NavConfig();
            Assert.Equal(0.15f, GhostVisualBuilder.ReadNavFloat(part, node, "FlashOn", 9f));
            Assert.Equal(9f, GhostVisualBuilder.ReadNavFloat(part, node, "Range", 9f));
            Assert.Equal(part.Color, GhostVisualBuilder.ReadNavVector(part, node, "Color", Vector3.one));
            node.AddValue("FlashOn", "0.5");
            node.AddValue("Color", "(0, 0.5, 1)");
            Assert.Equal(0.5f, GhostVisualBuilder.ReadNavFloat(part, node, "FlashOn", 9f));
            Assert.Equal(new Vector3(0f, 0.5f, 1f), GhostVisualBuilder.ReadNavVector(part, node, "Color", Vector3.one));
        }
    }
}
