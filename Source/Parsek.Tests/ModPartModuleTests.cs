using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// The mod part modules Parsek records and replays by name (<see cref="ModPartModuleTable"/>):
    /// the table, the state reading live and saved, both recorders, the seeds and the ghost's spin
    /// and engine clips. The mesh half needs the mods and is in the in-game ModPartModules cells.
    /// </summary>
    [Collection("Sequential")]
    public class ModPartModuleTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string RingPart = "sspx-inflatable-centrifuge-125-1";
        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public ModPartModuleTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Stand-ins with the mods' saved field names (public fields, as KSPFields are).
        internal class DecouplerShroudStub : PartModule
        {
            public bool shroudEnabled;
            public bool jettisoned;
        }

        internal class HabitatStub : PartModule
        {
            public bool Deployed;
            public string DeployAnimationName;
        }

        internal sealed class CentrifugeStub : HabitatStub
        {
            public bool Rotating;
        }

        internal sealed class JettisonStub : PartModule
        {
            public bool isJettisoned;
            public bool fairingEnabled;
        }

        internal sealed class ScalarStub : PartModule, IScalarModule
        {
            public float scalar;
            public bool throws;
            public string ScalarModuleID => "glow";
            public float GetScalar => throws ? throw new InvalidOperationException("no loop") : scalar;
            public bool CanMove => true;
            public EventData<float, float> OnMoving => null;
            public EventData<float> OnStop => null;
            public void SetScalar(float t) => scalar = t;
            public void SetUIRead(bool state) { }
            public void SetUIWrite(bool state) { }
            public bool IsMoving() => false;
        }

        private static ModPartModuleRow Row(string name)
        {
            ModPartModuleRow[] rows = ModPartModuleTable.RowsOf(name);
            Assert.True(rows.Length > 0, name);
            return rows[0];
        }

        // ------------------------------------------------------------- the table

        [Fact]
        public void EveryRow_IsCompleteForItsFamily_AndNamesNoStockModule()
        {
            // One row per module and family: only four modules have two families.
            Assert.Equal(ModPartModuleTable.Rows.Length,
                ModPartModuleTable.Rows.Select(r => (r.moduleName, r.family)).Distinct().Count());
            Assert.Equal(new[]
                {
                    ModPartModuleTable.BathymetryModuleName, ModPartModuleTable.CoolingTower, ModPartModuleTable.FlexoTubeModuleName,
                    ModPartModuleTable.MepLabModuleName,
                },
                ModPartModuleTable.Rows.GroupBy(r => r.moduleName).Where(g => g.Count() > 1).Select(g => g.Key));
            foreach (ModPartModuleRow row in ModPartModuleTable.Rows)
            {
                // A stock module only for one named part, and then the table does not cover it.
                Assert.Equal(row.lampPartName != null, typeof(Part).Assembly.GetType(row.moduleName) != null);
                Assert.Equal(row.lampPartName == null, ModPartModuleTable.Covers(row.moduleName));
                bool poses = row.family == ModPartStateFamily.Pose;
                bool level = row.family == ModPartStateFamily.Level;
                if (level) Assert.All(row.clips, c => Assert.True(c.fillLevel && c.clipField != null, row.moduleName));
                Assert.Equal(row.clipsOnly, !level && row.clips != null && row.stateField == null);
                if (row.family != ModPartStateFamily.HeatGlow && !poses && !level && !row.clipsOnly)
                    Assert.False(string.IsNullOrEmpty(row.stateField), row.moduleName);
                Assert.Equal(poses, row.poses != null && row.poses.Length > 0);
                Assert.All(row.poses ?? new ModPoseRow[0], p => Assert.True(
                    p.targetField != null && p.rate > 0f && (p.kind == ModPoseKind.ShowFrom
                        ? p.showModule != null && p.showObject != null && p.showFrom != null
                        : (p.transformField ?? p.clipName) != null || p.kind == ModPoseKind.LabArm), row.moduleName));
                if (row.family == ModPartStateFamily.Deploy && !row.clipsOnly)
                {
                    // A KSPWheel leg's clip is another module's: KspWheelSpec reads it.
                    Assert.True(row.clipField != null || row.clipName != null
                        || row.moduleName == KspWheelModule.BaseModuleName, row.moduleName);
                    Assert.True(row.deployedTime == 0f || row.deployedTime == 1f, row.moduleName);
                    Assert.Equal(1f, row.deployedTime + row.StowedTime);
                }
                // A fusion reactor's lamps have a builder of their own.
                if (row.family == ModPartStateFamily.Light && !ModPartModuleTable.IsFusionReactor(row.moduleName))
                    Assert.True(row.shaderProperty != null && (row.transformName != null || row.lamps != null), row.moduleName);
            }
            // Only Mk-33's landing gear has a stock animation and a stock status light that are lamps.
            foreach (string stock in new[] { "ModuleAnimateGeneric", ModPartModuleTable.StatusLight })
            {
                Assert.False(ModPartModuleTable.Covers(stock));
                Assert.False(ModPartModuleTable.Covers(stock, "GearSmall"));
                Assert.True(ModPartModuleTable.Covers(stock, "wbiMk33NoseGear"));
                Assert.True(ModPartModuleTable.Covers(stock, "wbiMk33MainGear"));
            }
            Assert.False(ModPartModuleTable.Covers(null));
        }

        // Station Parts plays its clips backwards: time 0 is the DEPLOYED pose.
        [Theory]
        [InlineData("ModuleDeployableHabitat", 1f, 0f)]
        [InlineData("ModuleDeployableCentrifuge", 1f, 0f)]
        [InlineData("ModuleCurvedSolarPanel", 0f, 1f)]
        public void TheClipRunsFromTheStowedEndToTheDeployedEnd(string module, float stowed, float deployed)
        {
            Assert.Equal(stowed, Row(module).StowedTime);
            Assert.Equal(deployed, Row(module).deployedTime);
        }

        // The clip starts at the press; the harvester's fan with it, and it stops dead.
        [Fact]
        public void SpaceDust_PlaysItsClipFromThePress_AndOnlyTheHarvesterHasAFan()
        {
            foreach (string name in new[] { "ModuleSpaceDustHarvester", "ModuleSpaceDustScanner", "ModuleSpaceDustTelescope" })
            {
                Assert.True(Row(name).startMarked && Row(name).ownClip, name);
                Assert.StartsWith("Enable", Row(name).pressEvent);
            }
            ModClipRow fan = Assert.Single(Row("ModuleSpaceDustHarvester").clips);
            Assert.Equal(ModClipKind.DeployLoop, fan.kind);
            Assert.Equal("LoopAnimationName", fan.clipField);
            Assert.True(fan.startsWithDeploy);
            Assert.Equal(0f, fan.returnSpeed);
            Assert.Null(Row("ModuleSpaceDustScanner").clips);
        }

        [Fact]
        public void TheClipNameComesFromTheModule_ElseFromTheRow()
        {
            var module = Module<HabitatStub>("ModuleDeployableHabitat");
            module.DeployAnimationName = "Retract";
            Assert.Equal("Retract", GhostVisualBuilder.ResolveModPartClipName(Row("ModuleDeployableHabitat"), module));
            Assert.Equal("PanelsExtend", GhostVisualBuilder.ResolveModPartClipName(Row("ModuleCurvedSolarPanel"), module));
        }

        // The name must read as KSP's runtime form, and the counterweight turns the other way.
        [Fact]
        public void EveryCentrifuge_HasARingAndACounterweightTurningTheOtherWay()
        {
            foreach (string part in new[]
            {
                RingPart, "sspx-inflatable-centrifuge-125-2", "sspx-inflatable-centrifuge-25-1",
                "sspx-expandable-centrifuge-375-1", "sspx-expandable-centrifuge-375-2", "sspx-expandable-centrifuge-5-1",
            })
            {
                Assert.True(ModPartModuleTable.TryGetSpinPart(part, out ModSpinBodyRow[] bodies), part);
                Assert.Equal(2, bodies.Length);
                Assert.True(bodies[0].degreesPerSecond * bodies[1].degreesPerSecond < 0f, part);
                Assert.Equal(1f, bodies[0].acceleration);
                Assert.Equal(2f, bodies[1].acceleration);
            }
            Assert.False(ModPartModuleTable.TryGetSpinPart("mk1pod", out _));
        }

        [Theory]
        [InlineData("ModuleDeployableHabitat", "True", (int)ModPartStateRead.On)]
        [InlineData("ModuleDeployableHabitat", "false", (int)ModPartStateRead.Off)]
        [InlineData("ModuleDeployableHabitat", "", (int)ModPartStateRead.Unreadable)]
        [InlineData("ModuleDeployableHabitat", null, (int)ModPartStateRead.Unreadable)]
        [InlineData("ModuleCurvedSolarPanel", "EXTENDED", (int)ModPartStateRead.On)]
        [InlineData("ModuleCurvedSolarPanel", "RETRACTED", (int)ModPartStateRead.Off)]
        [InlineData("ModuleCurvedSolarPanel", "EXTENDING", (int)ModPartStateRead.NoOpinion)]
        [InlineData("ModuleCurvedSolarPanel", "RETRACTING", (int)ModPartStateRead.NoOpinion)]
        [InlineData("ModuleCurvedSolarPanel", "BROKEN", (int)ModPartStateRead.NoOpinion)]
        [InlineData("ModuleSpaceDustHarvester", "True", (int)ModPartStateRead.On)]
        [InlineData("ModuleSpaceDustScanner", "False", (int)ModPartStateRead.Off)]
        public void StateTexts_MapToTheTwoEnds_AndTravelIsNoOpinion(string module, string raw, int expected)
            => Assert.Equal((ModPartStateRead)expected, Row(module).Classify(raw));

        [Fact]
        public void AFamilyOwnership_AndAStockModuleOfTheFamilyComesFirst()
        {
            bool Owns(int index, bool stockDeploy, params string[] names)
                => ModPartModuleTable.TryGetOwningRow(
                    names, index, ModPartModuleTable.RowsOf(names[index])[0].family, stockDeploy, out _);

            Assert.True(Owns(1, false, "ModuleAnimateGeneric", "ModuleDeployableHabitat"));
            Assert.False(Owns(1, true, "ModuleDeployableSolarPanel", "ModuleDeployableHabitat"));
            // Every deploy module owns its own clip; of the other families only the first does.
            Assert.True(Owns(0, false, "ModuleDeployableHabitat", "ModuleCurvedSolarPanel"));
            Assert.True(Owns(1, false, "ModuleDeployableHabitat", "ModuleCurvedSolarPanel"));
            Assert.False(Owns(1, false, "ModuleMultiJettison", "ModuleMultiJettison"));
            Assert.True(Owns(0, false, "ModuleMultiJettison"));
            Assert.False(Owns(1, false, "ModuleJettison", "ModuleMultiJettison"));
            Assert.True(Owns(0, false, "ModuleAdvancedColorChanger"));
            Assert.False(Owns(0, false, "ModuleAdvancedColorChanger", "ModuleLight"));
            // The colour animator also paints fuel lights: only a SystemHeat radiator glows by it.
            Assert.False(Owns(0, false, "ModuleSystemHeatColorAnimator"));
            Assert.True(Owns(0, true, "ModuleSystemHeatColorAnimator", "ModuleSystemHeatRadiator"));
            Assert.False(Owns(0, false, "ModuleSystemHeatColorAnimator", "ModuleSystemHeatRadiator", "ModuleAnimateHeat"));
        }

        // ------------------------------------------------------------- live reading

        internal static T Module<T>(string moduleName) where T : PartModule
        {
            T m = Alive<T>();
            m.moduleName = moduleName;
            return m;
        }

        private static void SetField(object target, Type declaring, string name, object value)
        {
            FieldInfo f = declaring.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.True(f != null, declaring.Name + "." + name);
            f.SetValue(target, value);
        }

        internal static Vessel MakeVessel(string partName, params PartModule[] modules)
        {
            Part p = Alive<Part>();
            p.persistentId = Pid;
            p.partInfo = Uninit<AvailablePart>();
            p.partInfo.name = partName;
            PartModuleList list = Uninit<PartModuleList>();
            SetField(list, typeof(PartModuleList), "modules", new List<PartModule>(modules));
            SetField(list, typeof(PartModuleList), "part", p);
            SetField(p, typeof(Part), "modules", list);
            Vessel v = Vessel(77u, alive: true, body: null);
            v.parts = new List<Part> { p };
            p.vessel = v;
            return v;
        }

        [Fact]
        public void AVesselWithoutATableModule_CachesNothing()
        {
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("mk1pod", Module<JettisonStub>("ModuleCommand")), "Recorder"));
            Assert.Null(ModPartModulePoll.Cache(null, "Recorder"));
            Assert.Empty(logLines);
        }

        [Fact]
        public void AModuleOfAnotherShape_IsLeftOutWithOneLine()
        {
            Vessel v = MakeVessel("sspx-inflatable-hab-125-1", Module<JettisonStub>("ModuleDeployableHabitat"));
            Assert.Null(ModPartModulePoll.Cache(v, "Recorder"));
            Assert.Null(ModPartModulePoll.Cache(v, "Recorder"));
            Assert.Single(logLines, l => l.Contains("[WARN][Recorder]") && l.Contains("has no Deployed"));
        }

        [Fact]
        public void AShroudThatWasNeverThere_ReadsAsGone()
        {
            var module = Module<JettisonStub>("ModuleMultiJettison");
            ModPartModuleEntry entry = ModPartModulePoll.BuildEntry(module, Row("ModuleMultiJettison"), out _);
            entry.module = module;
            module.fairingEnabled = true;
            Assert.Equal(ModPartStateRead.Off, entry.ReadState());
            module.fairingEnabled = false;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
            module.fairingEnabled = true;
            module.isJettisoned = true;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
        }

        // Decoupler Shroud's module is on every decoupler, most of them without a shroud.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADecouplerShroud_IsRecordedOnceWhenThrown_AndNeverForABareDecoupler(bool background)
        {
            var bare = Module<DecouplerShroudStub>("ModuleDecouplerShroud");
            Side none = background ? BackgroundSide(MakeVessel("decoupler", bare)) : ActiveSide(MakeVessel("decoupler", bare));
            none.Poll(1010.0);
            none.Poll(1020.0);
            Assert.Empty(none.Events());

            var shroud = Module<DecouplerShroudStub>("ModuleDecouplerShroud");
            shroud.shroudEnabled = true;
            Vessel v = MakeVessel("decoupler", shroud);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            shroud.jettisoned = true;
            side.Poll(1020.0);
            side.Poll(1021.0);
            Assert.Equal(new[] { (PartEventType.ShroudJettisoned, 1020.0) },
                side.Events().Select(e => (e.eventType, e.ut)));
        }

        [Theory]
        [InlineData(0.4f, true, 0.4f)]
        [InlineData(3f, true, 1f)]
        [InlineData(-1f, true, 0f)]
        [InlineData(float.NaN, false, 0f)]
        public void TheGlowIsTheModulesScalar_ClampedToOne(float raw, bool readable, float expected)
        {
            var module = Module<ScalarStub>("ModuleSystemHeatColorAnimator");
            module.scalar = raw;
            Assert.Equal(readable, ModPartModulePoll.TryReadGlow(module, out float glow));
            Assert.Equal(expected, glow);
            Assert.False(ModPartModulePoll.TryReadGlow(new object(), out _));
        }

        // The poll runs before the trajectory sample, so an exception that left it would cost the position.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGlowThatThrows_KeepsItsLastState_AndStopsNothing(bool background)
        {
            var glow = Module<ScalarStub>("ModuleSystemHeatColorAnimator");
            var shroud = Module<JettisonStub>("ModuleMultiJettison");
            shroud.fairingEnabled = true;
            Vessel v = MakeVessel("part", glow, Module<HabitatStub>("ModuleSystemHeatRadiator"), shroud);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            glow.scalar = 0.9f;
            side.Poll(1010.0);
            glow.throws = true;
            shroud.isJettisoned = true;
            side.Poll(1020.0);
            side.Poll(1021.0);
            glow.throws = false;
            side.Poll(1030.0);
            glow.scalar = 0f;
            side.Poll(1040.0);

            Assert.Equal(new[]
            {
                (PartEventType.ThermalAnimationHot, 1010.0), (PartEventType.ShroudJettisoned, 1020.0),
                (PartEventType.ThermalAnimationCold, 1040.0),
            }, side.Events().Select(e => (e.eventType, e.ut)));
            Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("threw when its glow was read")
                && l.Contains("InvalidOperationException: no loop"));
        }

        // ------------------------------------------------------------- both recorders

        internal sealed class Side
        {
            public Action<double> Poll;
            public Func<List<PartEvent>> Events;
            /// <summary>What the active recorder writes as it hands its ship to the background recorder.</summary>
            public Action HandOver;
        }

        /// <summary>A recorder's own checks by name; the mod part modules' when none is named.</summary>
        private static List<MethodInfo> Checks(Type recorder, string[] names)
            => (names.Length == 0 ? new[] { "CheckModPartModuleState" } : names)
                .Select(n => recorder.GetMethod(n, BindingFlags.Instance | BindingFlags.NonPublic)).ToList();

        private static void CollectOwnPolls(object owner, Type declaring, Vessel v)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            ((DeployLimitPoll)declaring.GetField("deployLimitPoll", any).GetValue(owner)).Collect(v);
            ((DrainValvePoll)declaring.GetField("drainValvePoll", any).GetValue(owner)).Collect(v);
        }

        internal static Side ActiveSide(Vessel v, params string[] checks)
        {
            var rec = new FlightRecorder();
            SetField(rec, typeof(FlightRecorder), "cachedModPartModules", ModPartModulePoll.Cache(v, "Recorder"));
            CollectOwnPolls(rec, typeof(FlightRecorder), v);
            List<MethodInfo> polls = Checks(typeof(FlightRecorder), checks);
            return new Side
            {
                Poll = ut =>
                {
                    SetPlanetariumUT(ut);
                    polls.ForEach(mi => mi.Invoke(rec, new object[] { v }));
                },
                Events = () => rec.PartEvents,
                HandOver = rec.WritePendingModPoses,
            };
        }

        internal static Side BackgroundSide(Vessel v, params string[] checks)
        {
            Type stateType = typeof(BackgroundRecorder).GetNestedType("BackgroundVesselState", BindingFlags.NonPublic);
            object state = Activator.CreateInstance(stateType, nonPublic: true);
            SetField(state, stateType, "vesselPid", v.persistentId);
            SetField(state, stateType, "recordingId", "rec_bg");
            SetField(state, stateType, "cachedModPartModules", ModPartModulePoll.Cache(v, "BgRecorder"));
            CollectOwnPolls(state, stateType, v);
            var rec = new Recording { RecordingId = "rec_bg" };
            var bg = new BackgroundRecorder(new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "r", ActiveRecordingId = "r" });
            List<MethodInfo> polls = Checks(typeof(BackgroundRecorder), checks);
            return new Side
            {
                Poll = ut => polls.ForEach(mi => mi.Invoke(bg, new object[] { v, state, rec, ut })),
                Events = () => rec.PartEvents,
            };
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACentrifugeFlight_WritesOneEventPerChange_InBothRecorders(bool background)
        {
            var module = Module<CentrifugeStub>("ModuleDeployableCentrifuge");
            Vessel v = MakeVessel(RingPart, Module<JettisonStub>("ModuleCommand"), module);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);

            side.Poll(1010.0);
            module.Deployed = true;
            side.Poll(1020.0);
            side.Poll(1021.0);
            module.Rotating = true;
            side.Poll(1030.0);
            side.Poll(1031.0);
            module.Rotating = false;
            side.Poll(1040.0);
            module.Deployed = false;
            side.Poll(1050.0);

            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 1), (PartEventType.ModuleSpinStarted, 1030.0, 0),
                (PartEventType.ModuleSpinStopped, 1040.0, 0), (PartEventType.DeployableRetracted, 1050.0, 1),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
            // The recorder saw the switch, so the ghost ramps from it.
            Assert.Equal(1f, side.Events()[1].value);
            Assert.All(side.Events(), e => Assert.Equal(Pid, e.partPersistentId));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoDeployModules_RecordEachUnderItsOwnIndex_AndOneSpin(bool background)
        {
            var first = Module<CentrifugeStub>("ModuleDeployableCentrifuge");
            var second = Module<CentrifugeStub>("ModuleDeployableCentrifuge");
            Vessel v = MakeVessel(RingPart, first, second);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            second.Deployed = second.Rotating = true;
            side.Poll(1010.0);
            first.Deployed = first.Rotating = true;
            side.Poll(1020.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1010.0, 1), (PartEventType.DeployableExtended, 1020.0, 0),
                (PartEventType.ModuleSpinStarted, 1020.0, 0),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
            Assert.Equal(new[] { 0, 1 }, ModPartModulePoll.ReadDeployModules(v.parts[0]).Select(m => m.Key));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ShroudAndGlow_AreRecordedInBothRecorders(bool background)
        {
            var shroud = Module<JettisonStub>("ModuleMultiJettison");
            shroud.fairingEnabled = true;
            var glow = Module<ScalarStub>("ModuleSystemHeatColorAnimator");
            Vessel v = MakeVessel("part", shroud, glow, Module<HabitatStub>("ModuleSystemHeatRadiator"));
            Side side = background ? BackgroundSide(v) : ActiveSide(v);

            side.Poll(1010.0);
            shroud.isJettisoned = true;
            glow.scalar = 1f;
            side.Poll(1020.0);
            side.Poll(1021.0);
            glow.scalar = 0f;
            side.Poll(1030.0);

            Assert.Equal(new[]
            {
                PartEventType.ShroudJettisoned, PartEventType.ThermalAnimationHot, PartEventType.ThermalAnimationCold,
            }, side.Events().Select(e => e.eventType).Where(t => t != PartEventType.ThermalAnimationMedium));
        }

        // ------------------------------------------------------------- start states

        private static Dictionary<uint, string> Names() => new Dictionary<uint, string> { { Pid, RingPart } };

        [Fact]
        public void ARecordingThatStartsDeployedAndTurning_SeedsBothAtFullRate()
        {
            var module = Module<CentrifugeStub>("ModuleDeployableCentrifuge");
            module.Deployed = module.Rotating = true;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel(RingPart, module).parts[0], sets, "Recorder");

            List<PartEvent> seeds = PartStateSeeder.EmitSeedEvents(sets, Names(), 1000.0, "Recorder");
            Assert.Contains(seeds, e => e.eventType == PartEventType.DeployableExtended && e.moduleIndex == 0);
            Assert.Equal(0f, Assert.Single(seeds, e => e.eventType == PartEventType.ModuleSpinStarted).value);
            Assert.Contains(logLines, l => l.Contains("Seeded mod part module") && l.Contains("spinning=True"));
        }

        [Fact]
        public void ASwitchDuringARailsSpan_IsReconciledBothWays_AndTheCloneIsItsOwn()
        {
            var on = new PartTrackingSets();
            on.spinningParts.Add(Pid);
            var off = PartStateSeeder.ClonePartTrackingSets(new PartTrackingSets());
            PartEvent start = Assert.Single(PartStateSeeder.EmitDiffEvents(off, on, Names(), 5.0, "BgRecorder"));
            Assert.Equal(PartEventType.ModuleSpinStarted, start.eventType);
            Assert.Equal(0f, start.value);
            PartTrackingSets clone = PartStateSeeder.ClonePartTrackingSets(on);
            on.spinningParts.Clear();
            Assert.Equal(PartEventType.ModuleSpinStopped,
                Assert.Single(PartStateSeeder.EmitDiffEvents(clone, on, Names(), 5.0, "BgRecorder")).eventType);
        }

        [Fact]
        public void ASplit_SeedsTheSpinTheTailStartsWith()
        {
            PartEvent Tail(params PartEvent[] head)
                => Assert.Single(RecordingOptimizer.BuildTransientStateSeeds(head.ToList(), 300.0));
            PartEvent on = Tail(Evt(100, PartEventType.ModuleSpinStarted, 1f));
            Assert.Equal(PartEventType.ModuleSpinStarted, on.eventType);
            Assert.Equal(300.0, on.ut);
            Assert.Equal(0f, on.value);
            Assert.Equal(PartEventType.ModuleSpinStopped,
                Tail(Evt(100, PartEventType.ModuleSpinStarted, 1f), Evt(200, PartEventType.ModuleSpinStopped, 1f)).eventType);
        }

        private static PartEvent Evt(double ut, PartEventType type, float value = 0f, int midx = 0)
            => new PartEvent { ut = ut, partPersistentId = Pid, eventType = type, partName = RingPart, value = value, moduleIndex = midx };

        internal static ConfigNode PartNode(params (string module, string key, string value)[] modules)
        {
            var node = new ConfigNode("PART");
            foreach (var group in modules.GroupBy(m => m.module))
            {
                ConfigNode m = node.AddNode("MODULE");
                m.AddValue("name", group.Key);
                foreach (var entry in group) if (entry.key != null) m.AddValue(entry.key, entry.value);
            }
            return node;
        }

        [Fact]
        public void TheSnapshot_GivesDeployAndSpin()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("ModuleDeployableCentrifuge", "Deployed", "True"), ("ModuleDeployableCentrifuge", "Rotating", "True")));
            Assert.Equal(true, b.animateGenericDeployed);
            Assert.Equal(true, b.modSpinning);

            b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(("ModuleCurvedSolarPanel", "SavedState", "RETRACTED")));
            Assert.Equal(false, b.animateGenericDeployed);
            Assert.Null(b.modSpinning);

            Assert.Equal(true, GhostVisualBuilder.TryParseSnapshotPartBaseline(
                PartNode(("ModuleAdvancedColorChanger", "animState", "True"))).colorChangerOn);
        }

        // The habitat's own state poses the part; a second clip on it (animTime) does not.
        [Fact]
        public void TheSnapshot_PrefersTheModModuleToAStandaloneClip()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("ModuleAnimateGeneric", "animTime", "1"), ("ModuleDeployableHabitat", "Deployed", "False")));
            Assert.Equal(false, b.animateGenericDeployed);
        }

        [Theory]
        [InlineData("ModuleMultiStateEngine", "False", true)]
        [InlineData("ModuleMultiStateEngine", "True", null)]
        [InlineData("ModuleGimbal", "False", null)]
        public void AModeClip_StartsAtTheModeStockSaved(string module, string runningPrimary, bool? expected)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                (module, null, null), ("MultiModeEngine", "runningPrimary", runningPrimary)));
            Assert.Equal(expected, b?.animateGenericDeployed);
        }

        [Theory]
        [InlineData("False", "True", false)]
        [InlineData("True", "True", true)]
        [InlineData("False", "False", true)]
        public void ADroppedReactorShroud_IsHiddenFromTheSnapshot(string jettisoned, string enabled, bool gone)
        {
            Assert.Equal(gone, GhostVisualBuilder.IsJettisonedInSnapshot(PartNode(
                ("ModuleMultiJettison", "isJettisoned", jettisoned), ("ModuleMultiJettison", "fairingEnabled", enabled))));
        }

        // ------------------------------------------------------------- event contract

        [Fact]
        public void TheSpinEvents_AreAppendedAfterTheOldOnes_AndAreCosmetic()
        {
            // Raw ints in sidecars: a renumber would change what a saved flight says.
            Assert.Equal(48, (int)PartEventType.RCSNozzles);
            Assert.Equal(49, (int)PartEventType.ModuleSpinStarted);
            Assert.Equal(50, (int)PartEventType.ModuleSpinStopped);
            Assert.Equal(51, (int)PartEventType.ModuleClipPlayed);
            foreach (var type in new[]
            {
                PartEventType.ModuleSpinStarted, PartEventType.ModuleSpinStopped, PartEventType.ModuleClipPlayed,
                PartEventType.ModulePoseSet,
            })
            {
                Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(type));
                Assert.False(RecordingOptimizer.IsPermanentVisualStateEvent(type));
                Assert.False(RecordingOptimizer.IsInertPartEventForTailTrim(Evt(1, type)));
            }
            Assert.Equal("module-spin", GhostPartEventApplyLog.SurfaceToken(GhostPartEventSurface.ModuleSpin));
            Assert.Equal("module-clip", GhostPartEventApplyLog.SurfaceToken(GhostPartEventSurface.ModuleClip));
            Assert.Equal("module-pose", GhostPartEventApplyLog.SurfaceToken(GhostPartEventSurface.ModulePose));
            Assert.DoesNotContain(logLines, l => l.Contains("unknown PartEventType"));
        }

        // ------------------------------------------------------------- the ghost's spin

        private static ModSpinBody Body(float rate, float acceleration)
            => new ModSpinBody { degreesPerSecond = rate, acceleration = acceleration };

        private static GhostPlaybackState StateWith(ModSpinGhostInfo spin) => new GhostPlaybackState
        {
            vesselName = "Station",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modSpins = new List<ModSpinGhostInfo> { spin } },
        };

        [Fact]
        public void ARecordedStart_RampsToTheRate_AndAStopRampsDownFromTheReachedAngle()
        {
            var spin = new ModSpinGhostInfo { partPersistentId = Pid, bodies = { Body(42f, 1f), Body(-84f, 2f) } };
            GhostPlaybackState state = StateWith(spin);
            Assert.Equal(GhostPartEventOutcome.Applied,
                GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(100.0, PartEventType.ModuleSpinStarted, 1f)));

            ModSpinBody ring = spin.bodies[0], counter = spin.bodies[1];
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(ring, 100.0), 6);
            Assert.Equal(50.0, GhostPlaybackLogic.ModSpinAngleAt(ring, 110.0), 6);
            Assert.Equal(10.0, GhostPlaybackLogic.ModSpinRateAt(ring, 110.0), 6);
            // Both reach their rate together after 42 s: ring at 882 deg, 42 deg a second from there.
            Assert.Equal(882.0 % 360.0, GhostPlaybackLogic.ModSpinAngleAt(ring, 142.0), 6);
            Assert.Equal((882.0 + 420.0) % 360.0, GhostPlaybackLogic.ModSpinAngleAt(ring, 152.0), 6);
            Assert.Equal(360.0 - 100.0, GhostPlaybackLogic.ModSpinAngleAt(counter, 110.0), 6);

            double atStop = GhostPlaybackLogic.ModSpinAngleAt(ring, 200.0);
            GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(200.0, PartEventType.ModuleSpinStopped, 1f));
            Assert.Equal(atStop, GhostPlaybackLogic.ModSpinAngleAt(ring, 200.0), 6);
            Assert.Equal((atStop + 882.0) % 360.0, GhostPlaybackLogic.ModSpinAngleAt(ring, 242.0), 6);
            Assert.Equal(GhostPlaybackLogic.ModSpinAngleAt(ring, 242.0), GhostPlaybackLogic.ModSpinAngleAt(ring, 9000.0), 6);
        }

        // A stop while still ramping up turns back from the rate reached, not from the full one.
        [Fact]
        public void AStopInTheMiddleOfTheRamp_TurnsBackFromTheRateReached()
        {
            var spin = new ModSpinGhostInfo { partPersistentId = Pid, bodies = { Body(42f, 1f) } };
            GhostPlaybackState state = StateWith(spin);
            GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(100.0, PartEventType.ModuleSpinStarted, 1f));
            GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(110.0, PartEventType.ModuleSpinStopped, 1f));
            Assert.Equal(10.0, GhostPlaybackLogic.ModSpinRateAt(spin.bodies[0], 110.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinRateAt(spin.bodies[0], 120.0), 6);
            Assert.Equal(100.0, GhostPlaybackLogic.ModSpinAngleAt(spin.bodies[0], 120.0), 6);
        }

        [Fact]
        public void ASeededSpin_IsAtFullRate_AndTwoPiecesOfOneFlightShowOneAngle()
        {
            var first = new ModSpinGhostInfo { partPersistentId = Pid, bodies = { Body(42f, 1f) } };
            var second = new ModSpinGhostInfo { partPersistentId = Pid, bodies = { Body(42f, 1f) } };
            Assert.True(GhostPlaybackLogic.ApplyModSpinBaseline(StateWith(first), Pid, true));
            GhostPlaybackLogic.ApplyModSpinEvent(StateWith(second), Evt(900.0, PartEventType.ModuleSpinStarted, 0f));
            Assert.Equal(42.0, GhostPlaybackLogic.ModSpinRateAt(first.bodies[0], 1000.0), 6);
            Assert.Equal(GhostPlaybackLogic.ModSpinAngleAt(first.bodies[0], 1000.0),
                GhostPlaybackLogic.ModSpinAngleAt(second.bodies[0], 1000.0), 6);
            // Snapshot and start seed say the same thing.
            Assert.Equal(GhostPartEventOutcome.AlreadyInState,
                GhostPlaybackLogic.ApplyModSpinEvent(StateWith(first), Evt(1000.0, PartEventType.ModuleSpinStarted, 0f)));
        }

        [Fact]
        public void ALoopOrAScrub_StartsFromTheSpawnState()
        {
            var spin = new ModSpinGhostInfo { partPersistentId = Pid, bodies = { Body(42f, 1f) } };
            GhostPlaybackState state = StateWith(spin);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline> { { Pid, new SnapshotPartBaseline { modSpinning = true } } };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.True(spin.spinning);
            double early = GhostPlaybackLogic.ModSpinAngleAt(spin.bodies[0], 50.0);

            GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(100.0, PartEventType.ModuleSpinStopped, 1f));
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.True(spin.spinning);
            Assert.Equal(early, GhostPlaybackLogic.ModSpinAngleAt(spin.bodies[0], 50.0), 6);

            GhostPlaybackLogic.ResetForLoopCycle(state, 2);
            Assert.False(spin.spinning);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(spin.bodies[0], 500.0));
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.True(spin.spinning);
        }

        [Fact]
        public void ASpinEvent_WithoutASpinPart_SaysWhy()
        {
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyModSpinEvent(new GhostPlaybackState(), Evt(1, PartEventType.ModuleSpinStarted)));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart, GhostPlaybackLogic.ApplyModSpinEvent(
                StateWith(new ModSpinGhostInfo { partPersistentId = 5u }), Evt(1, PartEventType.ModuleSpinStarted)));
        }

        // ------------------------------------------------------------- engine-driven parts

        private static DeployableGhostInfo Clip(EngineClipLink link, int engine = 0) => new DeployableGhostInfo
        {
            partPersistentId = Pid, transforms = new List<DeployableTransformState>(), clipLengthSeconds = 2f,
            engineClip = link, engineClipModuleIndex = engine,
        };

        [Fact]
        public void AnEngineShroud_OpensOnIgnition_AndClosesWhenTheLastEngineStops()
        {
            DeployableGhostInfo clip = Clip(EngineClipLink.AnyEngine);
            var state = new GhostPlaybackState { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, clip } } };
            void Play(double ut, PartEventType type, int midx, float value = 0f)
                => GhostPlaybackLogic.ApplyEngineLinkedMods(state, Evt(ut, type, value, midx), 100.0);

            Play(100.0, PartEventType.EngineShutdown, 0);
            Assert.False(clip.currentDeployed);
            Play(110.0, PartEventType.EngineIgnited, 0, 1f);
            Assert.True(clip.currentDeployed);
            Assert.True(clip.transitionActive);
            // A mode switch: the second engine starts before the first one's stop is written.
            Play(120.0, PartEventType.EngineIgnited, 1, 1f);
            Play(120.0, PartEventType.EngineShutdown, 0);
            Assert.True(clip.currentDeployed);
            Play(130.0, PartEventType.EngineThrottle, 1, 0f);
            Assert.True(clip.currentDeployed);
            Play(140.0, PartEventType.EngineShutdown, 1);
            Assert.False(clip.currentDeployed);
            // Another event family leaves it alone.
            Play(150.0, PartEventType.LightOn, 0);
            Assert.False(clip.currentDeployed);
        }

        [Fact]
        public void AnEngineRunningAtTheStart_SnapsTheShroudOpen()
        {
            DeployableGhostInfo clip = Clip(EngineClipLink.AnyEngine);
            var state = new GhostPlaybackState { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, clip } } };
            GhostPlaybackLogic.ApplyEngineLinkedMods(state, Evt(100.0, PartEventType.EngineIgnited, 1f), 100.0);
            Assert.True(clip.currentDeployed);
            Assert.False(clip.transitionActive);
        }

        [Theory]
        // engine event of module, running, moves the clip, to open
        [InlineData(1, true, true, true)]
        [InlineData(0, true, true, false)]
        [InlineData(1, false, false, false)]
        [InlineData(0, false, false, false)]
        public void AModeClip_FollowsWhichEngineStarts_AndHoldsThroughAShutdown(int engine, bool running, bool moves, bool open)
        {
            bool result = GhostPlaybackLogic.TryResolveEngineClipTarget(Clip(EngineClipLink.EngineModule, 1), engine, running, out bool target);
            Assert.Equal(moves, result);
            if (moves) Assert.Equal(open, target);
            Assert.False(GhostPlaybackLogic.TryResolveEngineClipTarget(Clip(EngineClipLink.None), engine, true, out _));
        }

        [Fact]
        public void TheSecondMode_IsTheEngineStockNames_ElseTheSecondOne()
        {
            Assert.Equal(0, GhostVisualBuilder.ResolveSecondEngineIndex(new[] { "Closed", "Open" }, "Closed"));
            Assert.Equal(1, GhostVisualBuilder.ResolveSecondEngineIndex(new[] { "A", "B" }, null));
            Assert.Equal(1, GhostVisualBuilder.ResolveSecondEngineIndex(new[] { "A", "B" }, "Other"));
            Assert.Equal(-1, GhostVisualBuilder.ResolveSecondEngineIndex(new[] { "A" }, null));
        }

        [Fact]
        public void APropeller_TurnsWhileTheEngineRuns_AndBlursFromThirtyPercent()
        {
            var spin = new ModSpinGhostInfo { partPersistentId = Pid, followsEngine = true, bodies = { Body(600f, 0f) } };
            GhostPlaybackState state = StateWith(spin);
            void Play(PartEventType type, float value) => GhostPlaybackLogic.ApplyEngineLinkedMods(state, Evt(100.0, type, value), 0.0);

            Play(PartEventType.EngineIgnited, 0.1f);
            Assert.True(spin.spinning);
            Assert.False(spin.blurred);
            Assert.Equal(600.0, GhostPlaybackLogic.ModSpinRateAt(spin.bodies[0], 100.0), 6);
            Play(PartEventType.EngineThrottle, 0.3f);
            Assert.True(spin.blurred);
            Play(PartEventType.EngineThrottle, 0.29f);
            Assert.False(spin.blurred);
            Play(PartEventType.EngineThrottle, 1f);
            Play(PartEventType.EngineShutdown, 0f);
            Assert.False(spin.spinning);
            Assert.False(spin.blurred);
            // A recorded centrifuge event does not reach a propeller.
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyModSpinEvent(state, Evt(1, PartEventType.ModuleSpinStarted)));
        }

        [Theory]
        [InlineData("0,1,0", 0f, 1f, 0f)]
        [InlineData("0, 0, -1", 0f, 0f, -1f)]
        [InlineData("1,x,0", 1f, 0f, 0f)]
        [InlineData("0,1", 0f, 0f, 1f)]
        [InlineData("", 0f, 0f, 1f)]
        [InlineData(null, 0f, 0f, 1f)]
        public void ThePropellerAxis_IsTheModulesOwn(string text, float x, float y, float z)
            => Assert.Equal(new UnityEngine.Vector3(x, y, z), GhostVisualBuilder.ParsePropAxis(text));

        [Theory]
        [InlineData("False", "False", 600f)]
        [InlineData("True", "False", -600f)]
        [InlineData("False", "True", -600f)]
        [InlineData("True", "True", 600f)]
        [InlineData(null, null, 600f)]
        public void AMirroredOrReversedPropeller_TurnsTheOtherWay(string mirror, string reverse, float rate)
            => Assert.Equal(rate, GhostVisualBuilder.ResolvePropDegreesPerSecond(10f, mirror, reverse));

        [Fact]
        public void ThePropellerBlades_AreACommaList()
        {
            Assert.Equal(new[] { "Blade001", "Blade002" }, GhostVisualBuilder.SplitTransformNames("Blade001, Blade002,"));
            Assert.Equal(new[] { "LowerFan" }, GhostVisualBuilder.SplitTransformNames("LowerFan"));
            Assert.Empty(GhostVisualBuilder.SplitTransformNames(null));
        }

        [Theory]
        [InlineData("0", 0f, 0.83f, true, 0f)]
        [InlineData("50", 0f, 0.8f, true, 0.4f)]
        [InlineData("100", 0.1f, 0.9f, true, 0.9f)]
        [InlineData("140", 0f, 0.8f, true, 0.8f)]
        [InlineData(null, 0f, 0.8f, false, 0f)]
        [InlineData("NaN", 0f, 0.8f, false, 0f)]
        public void ALegStandsWhereItsSavedExtensionPutsIt(string saved, float min, float max, bool ok, float travel)
        {
            Assert.Equal(ok, GhostVisualBuilder.TryResolveLegTravel(saved, min, max, out float actual));
            Assert.Equal((double)travel, actual, 5);
        }

        [Fact]
        public void ThePropellersFlags_AreReadFromTheSavedPart_PerSpinner()
        {
            var part = new ConfigNode("PART");
            Assert.Null(GhostVisualBuilder.ReadSavedPropField(null, 0, "mirrorRotation"));
            Assert.Null(GhostVisualBuilder.ReadSavedPropField(part, 0, "mirrorRotation"));
            part.AddNode("MODULE").AddValue("name", "ModuleEngines");
            ConfigNode first = part.AddNode("MODULE");
            first.AddValue("name", "WBIPropSpinner");
            first.AddValue("mirrorRotation", "False");
            ConfigNode second = part.AddNode("MODULE");
            second.AddValue("name", "WBIPropSpinner");
            second.AddValue("mirrorRotation", "True");
            Assert.Equal("False", GhostVisualBuilder.ReadSavedPropField(part, 0, "mirrorRotation"));
            Assert.Equal("True", GhostVisualBuilder.ReadSavedPropField(part, 1, "mirrorRotation"));
            Assert.Null(GhostVisualBuilder.ReadSavedPropField(part, 2, "mirrorRotation"));
        }

        [Theory]
        [InlineData("ModuleDeployableHabitat", true)]
        [InlineData("ModuleDeployableEngine", true)]
        [InlineData("ModuleMultiStateEngine", true)]
        [InlineData("WBIPropSpinner", true)]
        [InlineData("ModuleAdjustableLeg", true)]
        [InlineData("DMModuleScienceAnimate", true)]
        [InlineData("DMBathymetry", true)]
        [InlineData("FSpropellerTweak", true)]
        [InlineData("FSanimateManually", true)]
        [InlineData("FSwing", true)]
        [InlineData("FSairBrake", true)]
        [InlineData("FSVTOLrotator", true)]
        [InlineData("FusionReactor", true)]
        [InlineData("ModuleColorAnimator", true)]
        [InlineData("ModulePulseEngineAnimator", true)]
        [InlineData("DMSeismicSensor", false)]
        [InlineData("ModuleAnimateGeneric", false)]
        [InlineData("ModuleActiveRadiator", false)]
        [InlineData(null, false)]
        public void OnlyTheListedModules_GiveTheGhostAnythingToBuild(string module, bool expected)
            => Assert.Equal(expected, GhostVisualBuilder.IsModPartVisualModuleName(module));
    }
}
