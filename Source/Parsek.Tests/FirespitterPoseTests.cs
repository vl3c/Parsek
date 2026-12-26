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
    /// The parts Firespitter moves by code (todo FIRESPITTER-WINGS): the F-86 wing's flaps and slats, the air
    /// brake and the tilting engines, from the recorder's readings to the ghost's pose. The stand-ins carry
    /// the member names and defaults of Firespitter 7.17's modules.
    /// </summary>
    [Collection("Sequential")]
    public class FirespitterPoseTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const int Flap = 0, Slat = 1;
        private const string Wing = ModPartModuleTable.FirespitterWingModuleName;
        private const string Brake = ModPartModuleTable.FirespitterAirBrakeModuleName;
        private const string Tilt = ModPartModuleTable.FirespitterTiltModuleName;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public FirespitterPoseTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            ModPartPoses.AutomaticPoseForTesting = null;
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class WingStub : PartModule
        {
#pragma warning disable 0649, 0169
            public float flapTarget;
            public bool leadingEdgeExtended;
            public string flapName, controlSurfaceName, leadingEdgeTopName, leadingEdgeBottomName;
            public Vector3 controlSurfaceAxis;
            public float flapSpeed, leadingEdgeSpeed;
            public bool autoDeployLeadingEdge, allowInvertOnLeft;
            internal bool FARActive;
#pragma warning restore 0649, 0169
        }

        private sealed class AngleStub : PartModule
        {
            public float targetAngle;
            public string targetPartObject;
        }

        private static WingStub F86Wing()
        {
            var wing = Module<WingStub>(Wing);
            wing.flapName = "obj_flap";
            wing.controlSurfaceName = "obj_ctrlSrf";
            wing.leadingEdgeTopName = "leading_edge_top";
            wing.leadingEdgeBottomName = "leading_edge_bottom";
            wing.controlSurfaceAxis = new Vector3(1f, 0f, 0f);
            wing.flapSpeed = 0.3f;
            wing.leadingEdgeSpeed = 0.01f;
            wing.autoDeployLeadingEdge = wing.allowInvertOnLeft = true;
            return wing;
        }

        private static AngleStub Angle(string module)
        {
            var stub = Module<AngleStub>(module);
            stub.targetPartObject = "airBrake";
            return stub;
        }

        private static ModPoseRow Pose(string module, int slot = 0) => ModPartModuleTable.RowsOf(module)[0].poses[slot];

        private static Side SideOf(Vessel v, bool background) => background ? BackgroundSide(v) : ActiveSide(v);

        private static IEnumerable<(double, int, float)> Poses(Side side)
        {
            Assert.All(side.Events(), e => Assert.Equal((PartEventType.ModulePoseSet, Pid), (e.eventType, e.partPersistentId)));
            return side.Events().Select(e => (e.ut, e.moduleIndex, e.value));
        }

        private static PartEvent Evt(double ut, float value, int ordinal) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = "FSfighterJetWing",
            eventType = PartEventType.ModulePoseSet, value = value, moduleIndex = ordinal,
        };

        private static readonly Dictionary<uint, string> Names = new Dictionary<uint, string> { { Pid, "FSfighterJetWing" } };

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EachFlapStep_WritesItsTarget_AlsoUpwards(bool background)
        {
            WingStub wing = F86Wing();
            Side side = SideOf(MakeVessel("FSfighterJetWing", wing), background);
            side.Poll(1010.0);
            wing.flapTarget = 10f;
            side.Poll(1020.0);
            wing.flapTarget = 20f;
            side.Poll(1020.1);
            side.Poll(1021.0);
            wing.flapTarget = -10f;
            side.Poll(1030.0);
            wing.flapTarget = 0f;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (1020.0, Flap, 10f), (1020.1, Flap, 20f), (1030.0, Flap, -10f), (1040.0, Flap, 0f),
            }, Poses(side));
            Assert.Contains(logLines, l => l.Contains("Part event: ModulePoseSet 'FSfighterJetWing'") && l.Contains("value=-10"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASlatThatFlickersAtItsSpeed_WritesNothing_AndOneThatStays_IsDatedWhereItBegan(bool background)
        {
            WingStub wing = F86Wing();
            wing.leadingEdgeExtended = true;
            Side side = SideOf(MakeVessel("FSfighterJetWing", wing), background);
            side.Poll(1000.0);
            side.Poll(1000.5);
            Assert.Equal(new[] { (1000.0, Slat, 1f) }, Poses(side));

            // Round the 90 m/s the module works at.
            for (int i = 0; i < 40; i++)
            {
                wing.leadingEdgeExtended = i % 2 == 0;
                side.Poll(1010.0 + i * 0.1);
            }
            wing.leadingEdgeExtended = true;
            side.Poll(1015.0);
            Assert.Single(side.Events());

            wing.leadingEdgeExtended = false;
            side.Poll(1020.0);
            side.Poll(1020.4);
            Assert.Single(side.Events());
            side.Poll(1020.6);
            side.Poll(1022.0);
            Assert.Equal(new[] { (1000.0, Slat, 1f), (1020.0, Slat, 0f) }, Poses(side));
        }

        [Fact]
        public void ASlatStillSettling_IsWrittenAtTheHandOverToTheBackground_Once()
        {
            WingStub wing = F86Wing();
            Side side = SideOf(MakeVessel("FSfighterJetWing", wing), background: false);
            side.Poll(1000.0);
            side.HandOver();
            Assert.Empty(side.Events());
            wing.leadingEdgeExtended = true;
            side.Poll(1100.0);
            side.Poll(1100.3);
            Assert.Empty(side.Events());
            side.HandOver();
            side.HandOver();
            side.Poll(1101.0);
            Assert.Equal(new[] { (1100.0, Slat, 1f) }, Poses(side));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheAirBrakeAndTheTilt_WriteSignedDegrees(bool background)
        {
            AngleStub brake = Angle(Brake), tilt = Angle(Tilt);
            Side side = SideOf(MakeVessel("both", brake, tilt), background);
            brake.targetAngle = 45f;
            tilt.targetAngle = -90f;
            side.Poll(1010.0);
            tilt.targetAngle = -80f;
            side.Poll(1011.0);
            Assert.Equal(new[] { (1010.0, 0, 45f), (1010.0, 1, -90f), (1011.0, 1, -80f) }, Poses(side));
        }

        [Fact]
        public void AWingThatNamesNoFlapOrSlat_AndOneUnderFerram_RecordNothing()
        {
            WingStub plain = F86Wing();
            plain.flapName = plain.leadingEdgeTopName = "";
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("FSpropWing", plain), "Recorder"));

            WingStub onlySlat = F86Wing();
            onlySlat.flapName = null;
            List<ModPartModuleEntry> cached = ModPartModulePoll.Cache(MakeVessel("w", onlySlat), "Recorder");
            Assert.Equal(Slat, Assert.Single(Assert.Single(cached).poses).ordinal);

            WingStub ferram = F86Wing();
            ferram.FARActive = true;
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("w", ferram), "Recorder"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void AModuleOfAnotherShape_IsLeftOutWithOneLine()
        {
            var other = Module<WingStub>(Brake);
            other.flapName = "x";
            // No targetPartObject at all: nothing it names, nothing to record.
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("b", other), "Recorder"));

            var renamed = Module<RenamedStub>(Brake);
            renamed.targetPartObject = "airBrake";
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("b", renamed), "Recorder"));
            Assert.Single(logLines, l => l.Contains("[WARN][Recorder]") && l.Contains("has no targetAngle"));
        }

        private sealed class RenamedStub : PartModule
        {
            public string targetPartObject;
        }

        // The recorder sees modules, the snapshot MODULE nodes, the ghost the prefab: they number the poses alike.
        [Fact]
        public void ThePoses_AreNumberedOverThePart_WhateverTheConfigLeavesOut()
        {
            string[] names = { "ModuleCommand", Wing, Brake, "FSwheel", Tilt };
            Assert.Equal(new[] { 0, 0, 2, 3, 3 },
                Enumerable.Range(0, names.Length).Select(i => ModPartPoses.FirstOrdinal(names, i)));
            for (int i = 0; i < names.Length; i++)
                if (ModPartModuleTable.TryGetRow(names[i], ModPartStateFamily.Pose, out _))
                    Assert.True(ModPartModuleTable.TryGetOwningRow(names, i, ModPartStateFamily.Pose, false, out _));
            Assert.True(ModPartModuleTable.TryGetOwningRow(new[] { Brake, Brake }, 1, ModPartStateFamily.Pose, true, out _));

            WingStub noFlap = F86Wing();
            noFlap.flapName = "";
            AngleStub brake = Angle(Brake);
            List<int> ordinals = ModPartModulePoll.PoseOrdinals(MakeVessel("w", noFlap, brake).parts[0]);
            Assert.Equal(new[] { 1, 2 }, ordinals);
        }

        // ------------------------------------------------------------- start states

        [Fact]
        public void ARecordingThatStartsWithFlapsDown_SeedsTheTarget_WithNoWait()
        {
            WingStub wing = F86Wing();
            Part part = MakeVessel("FSfighterJetWing", wing).parts[0];
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Empty(PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder"));

            wing.flapTarget = -20f;
            wing.leadingEdgeExtended = true;
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Contains(logLines, l => l.Contains("Seeded mod part module") && l.Contains("poses=2"));
            Assert.Equal(new[] { (Flap, -20f), (Slat, 1f) },
                PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder")
                    .Where(e => e.eventType == PartEventType.ModulePoseSet && e.ut == 1000.0)
                    .Select(e => (e.moduleIndex, e.value)));

            wing.flapTarget = 0f;
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Equal(1f, Assert.Single(sets.modPoseTargets).Value);
        }

        [Fact]
        public void ATargetChangedOnRails_IsReconciledBothWays_AndTheCloneIsItsOwn()
        {
            var down = new PartTrackingSets();
            down.modPoseTargets[FlightRecorder.EncodeEngineKey(Pid, Flap)] = -40f;
            var rest = new PartTrackingSets();
            PartEvent evt = Assert.Single(PartStateSeeder.EmitDiffEvents(rest, down, Names, 5.0, "BgRecorder"));
            Assert.Equal((PartEventType.ModulePoseSet, Flap, -40f), (evt.eventType, evt.moduleIndex, evt.value));
            PartTrackingSets clone = PartStateSeeder.ClonePartTrackingSets(down);
            down.modPoseTargets.Clear();
            Assert.Equal(0f, Assert.Single(PartStateSeeder.EmitDiffEvents(clone, down, Names, 5.0, "BgRecorder")).value);
        }

        [Fact]
        public void ASplit_SeedsTheTargetOfEachPose_AndTheRest()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Evt(100, 10f, Flap), Evt(105, -30f, Flap), Evt(110, 1f, Slat), Evt(120, 0f, Slat),
            }, 300.0);
            Assert.Equal(new[] { (Flap, -30f), (Slat, 0f) }, seeds.Select(s => (s.moduleIndex, s.value)));
            Assert.All(seeds, s => Assert.Equal((300.0, PartEventType.ModulePoseSet), (s.ut, s.eventType)));
        }

        [Fact]
        public void TheSnapshot_GivesEverySavedTarget()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("ModuleCommand", "x", "y"), (Wing, "flapTarget", "-20"), (Wing, "leadingEdgeExtended", "True"),
                (Brake, "targetAngle", "0")));
            Assert.Equal(new[]
            {
                new KeyValuePair<int, float>(Flap, -20f), new KeyValuePair<int, float>(Slat, 1f),
                new KeyValuePair<int, float>(2, 0f),
            }, b.modPoseTargets);
            Assert.True(b.HasAnyBaseline);
        }

        [Fact]
        public void APromotedPart_WritesTheTargetItsRecordingDoesNotShow()
        {
            var live = new PartTrackingSets();
            live.modPoseTargets[FlightRecorder.EncodeEngineKey(Pid, Flap)] = 30f;
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "w", modPoses = new List<int> { Flap },
                spawn = new SnapshotPartBaseline
                {
                    modPoseTargets = new List<KeyValuePair<int, float>>
                    {
                        new KeyValuePair<int, float>(Flap, 10f),
                        // A wing without a slat that was toggled all the same: not a pose of the live part.
                        new KeyValuePair<int, float>(Slat, 1f),
                    },
                },
            };
            PartEvent evt = Assert.Single(Promote(live, fact));
            Assert.Equal((PartEventType.ModulePoseSet, Flap, 30f), (evt.eventType, evt.moduleIndex, evt.value));
            Assert.Empty(Promote(live, fact, Evt(200, 30f, Flap)));
            fact.spawn.modPoseTargets[0] = new KeyValuePair<int, float>(Flap, 30f);
            Assert.Empty(Promote(live, fact));
        }

        private static List<PartEvent> Promote(PartTrackingSets live, PromotionPartFacts fact, params PartEvent[] recorded)
        {
            var events = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(live, new List<PromotionPartFacts> { fact },
                recorded.ToList(), events, 500.0, 400.0, 500.0, "Recorder");
            return events;
        }

        // ------------------------------------------------------------- what the player did

        [Fact]
        public void ASlatTheModuleWorksItself_IsNobodysAction_AndAFlapIs()
        {
            string[] names = { "ModuleCommand", Wing };
            WingStub wing = F86Wing();
            Assert.True(ModPartPoses.IsAutomatic(names, _ => wing, Slat));
            Assert.False(ModPartPoses.IsAutomatic(names, _ => wing, Flap));
            Assert.False(ModPartPoses.IsAutomatic(names, _ => wing, 2));
            wing.autoDeployLeadingEdge = false;
            Assert.False(ModPartPoses.IsAutomatic(names, _ => wing, Slat));

            ModPartPoses.AutomaticPoseForTesting = (part, ordinal) => ordinal == Slat;
            Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Evt(10, 1f, Slat)));
            Assert.True(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Evt(10, 10f, Flap)));
            // The tail trim is a frozen rule (SplitRuleFrozenProofTests): every pose event, a slat's
            // own move included, keeps the tail before it.
            Assert.False(RecordingOptimizer.IsInertPartEventForTailTrim(Evt(10, 1f, Slat)));
            Assert.False(RecordingOptimizer.IsInertPartEventForTailTrim(Evt(10, 10f, Flap)));
            // A part that is not installed any more keeps the event.
            ModPartPoses.AutomaticPoseForTesting = null;
            Assert.False(ModPartPoses.IsAutomaticEvent(Evt(10, 1f, Slat)));
        }

        // ------------------------------------------------------------- the ghost

        private static ModPoseGhostInfo Info(int ordinal, double rate)
            => new ModPoseGhostInfo { partPersistentId = Pid, ordinal = ordinal, unitsPerSecond = rate };

        private static GhostPlaybackState StateWith(params ModPoseGhostInfo[] poses) => new GhostPlaybackState
        {
            vesselName = "Sabre",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = poses.ToList() },
        };

        [Fact]
        public void AFlap_RunsToEachTargetAtItsRate_FromWhereItStands_AndSnapsAtTheStart()
        {
            ModPoseGhostInfo flap = Info(Flap, 18.0);
            GhostPlaybackState state = StateWith(flap);
            GhostPartEventOutcome Apply(double ut, float target)
                => GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(ut, target, Flap), 10.0);

            Assert.Equal(GhostPartEventOutcome.Applied, Apply(10.0, 20f));
            Assert.Equal(20.0, GhostPlaybackLogic.ModPoseValueAt(flap, 10.0), 6);
            Apply(20.0, 38f);
            Assert.Equal(29.0, GhostPlaybackLogic.ModPoseValueAt(flap, 20.5), 6);
            // Sent back half way, through the rest and up.
            Apply(20.5, -7f);
            Assert.Equal(11.0, GhostPlaybackLogic.ModPoseValueAt(flap, 21.5), 6);
            Assert.Equal(-7.0, GhostPlaybackLogic.ModPoseValueAt(flap, 22.5), 6);
            Assert.Equal(-7.0, GhostPlaybackLogic.ModPoseValueAt(flap, 900.0), 6);
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(30.0, -7f));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(30.0, 1f, Slat), 10.0));
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyModPoseEvent(new GhostPlaybackState(), Evt(30.0, 1f, Slat), 10.0));
        }

        [Fact]
        public void ARestartedReplay_GoesBackToTheSnapshotsTargets()
        {
            ModPoseGhostInfo flap = Info(Flap, 18.0), slat = Info(Slat, 0.6);
            GhostPlaybackState state = StateWith(flap, slat);
            Assert.Equal(2, GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline
            {
                modPoseTargets = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(Flap, 30f) },
            }));
            Assert.Equal((30.0, 0.0), (flap.writtenValue, slat.writtenValue));
            GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(100.0, 0f, Flap), 50.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(flap, 200.0));
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal(30.0, GhostPlaybackLogic.ModPoseValueAt(flap, 60.0));
        }

        private static void Same(Quaternion expected, Quaternion actual)
            => Assert.True(Math.Abs(Quaternion.Dot(expected, actual)) > 0.999999f, $"expected {expected}, got {actual}");

        [Fact]
        public void EulerRotation_IsUnitysOrder()
        {
            void Turns(Vector3 angles, Vector3 from, Vector3 to)
            {
                Vector3 got = TrajectoryMath.PureRotateVector(GhostPlaybackLogic.EulerRotation(angles), from);
                Assert.True((got - to).magnitude < 1e-5f, $"{angles}: {from} -> {got}, not {to}");
            }
            Vector3 x = new Vector3(1f, 0f, 0f), y = new Vector3(0f, 1f, 0f), z = new Vector3(0f, 0f, 1f);
            Turns(new Vector3(90f, 0f, 0f), z, -y);
            Turns(new Vector3(0f, 90f, 0f), z, x);
            Turns(new Vector3(0f, 0f, 90f), x, y);
            // Z, then X, then Y: x goes to y, on to z, on to x.
            Turns(new Vector3(90f, 90f, 90f), x, x);
        }

        // The F-86 wing's flap is written from the aileron's rest, half a turn about X that stands 0.34
        // degrees off the flap's own; the left wing turns it the other way.
        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void TheWingsFlap_TurnsAboutTheAileronsRest(float side)
        {
            var rest = new Vector3(0f, 179.66f, 180f);
            var flap = new ModPoseGhostInfo { baseAngles = rest, anglesPerDegree = new Vector3(side, 0f, 0f) };
            Same(GhostPlaybackLogic.EulerRotation(rest), GhostPlaybackLogic.ModPoseRotation(flap, 0.0));
            Quaternion down = GhostPlaybackLogic.ModPoseRotation(flap, 40.0);
            Same(GhostPlaybackLogic.EulerRotation(new Vector3(40f * side, 179.66f, 180f)), down);
            float turned = 2f * Mathf.Acos(Math.Abs(Quaternion.Dot(down, GhostPlaybackLogic.EulerRotation(rest)))) * Mathf.Rad2Deg;
            Assert.Equal(40.0, (double)turned, 1);
        }

        [Fact]
        public void TheAirBrake_TurnsFromItsRest_AndTheTilt_FromNoAngle_BothTheNegativeWay()
        {
            Quaternion rest = TrajectoryMath.PureAngleAxis(30f, new Vector3(0f, 1f, 0f));
            var brake = new ModPoseGhostInfo { before = rest, anglesPerDegree = new Vector3(-1f, 0f, 0f) };
            Same(TrajectoryMath.PureMultiply(rest, TrajectoryMath.PureAngleAxis(-45f, new Vector3(1f, 0f, 0f))),
                GhostPlaybackLogic.ModPoseRotation(brake, 45.0));
            Assert.Equal((-1f, -1f), (Pose(Brake).sign, Pose(Tilt).sign));
            Assert.Equal((ModPoseKind.Turn, ModPoseKind.Euler), (Pose(Brake).kind, Pose(Tilt).kind));
        }

        [Fact]
        public void TheSlat_SlidesBetweenItsTwoEnds()
        {
            var slat = new ModPoseGhostInfo
            {
                slides = true, fromPosition = new Vector3(0.6167f, 0.0153f, 0f), toPosition = new Vector3(0.5145f, 0.22f, 0f),
            };
            Assert.Equal(slat.fromPosition, GhostPlaybackLogic.ModPosePosition(slat, 0.0));
            Assert.True((GhostPlaybackLogic.ModPosePosition(slat, 0.5) - new Vector3(0.5656f, 0.11765f, 0f)).magnitude < 1e-5f);
            Assert.True((GhostPlaybackLogic.ModPosePosition(slat, 1.0) - slat.toPosition).magnitude < 1e-6f);
        }

        [Fact]
        public void TheRates_AreTheModulesStepsPerFrameAndTick()
        {
            WingStub wing = F86Wing();
            Assert.Equal(18.0, GhostVisualBuilder.ResolveModPoseRate(Pose(Wing, Flap), wing), 4);
            Assert.Equal(0.6, GhostVisualBuilder.ResolveModPoseRate(Pose(Wing, Slat), wing), 4);
            Assert.Equal(50.0, GhostVisualBuilder.ResolveModPoseRate(Pose(Brake), Angle(Brake)), 4);
            Assert.Equal(50.0, GhostVisualBuilder.ResolveModPoseRate(Pose(Tilt), Angle(Tilt)), 4);
        }

        [Theory]
        [InlineData("True", "True", "0,0,0,1", true)]
        [InlineData("True", "False", "0,0,1,0", false)]
        // Saved before its first frame in flight, the flag still at its default: by the part's place.
        [InlineData("False", "True", "0,0,0,1", false)]
        [InlineData("False", "True", "0,0,1,0", true)]
        [InlineData("False", "True", "0,1,0,0", true)]
        [InlineData(null, null, null, false)]
        public void TheSideOfTheWing_IsTheSavedOne_ElseWhereItsRightPoints(
            string known, string pointsLeft, string rotation, bool left)
        {
            ConfigNode saved = null;
            if (known != null)
            {
                saved = new ConfigNode("MODULE");
                saved.AddValue("positionOnVesselSet", known);
                saved.AddValue("wingIsPointingLeft", pointsLeft);
            }
            var part = new ConfigNode("PART");
            if (rotation != null) part.AddValue("rotation", rotation);
            WingStub wing = F86Wing();
            Assert.Equal(left, GhostVisualBuilder.StandsOnTheLeft(Pose(Wing, Flap), wing, saved, part));
            Assert.False(GhostVisualBuilder.StandsOnTheLeft(Pose(Brake), Angle(Brake), saved, part));
            wing.allowInvertOnLeft = false;
            Assert.Equal(left && known == "True", GhostVisualBuilder.StandsOnTheLeft(Pose(Wing, Flap), wing, saved, part));
        }
    }
}
