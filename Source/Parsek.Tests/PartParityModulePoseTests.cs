using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The parity sweep's <c>module-pose</c> family (design-part-ghost-parity.md D.13): which cases a part
    /// gets, what its module starts from, how it is pressed and when it is done.
    /// </summary>
    public class PartParityModulePoseTests
    {
        private const string Wing = ModPartModuleTable.FirespitterWingModuleName;
        private const string Brake = ModPartModuleTable.FirespitterAirBrakeModuleName;
        private const string Tilt = ModPartModuleTable.FirespitterTiltModuleName;
        private const string Ferram = ModPartModuleTable.FerramSurfaceModuleName;

        private static PartParityStateModule Mod(int index, string name, params string[] kv)
        {
            var m = new PartParityStateModule { Index = index, Name = name, Config = new ConfigNode("MODULE") };
            m.TypeChain.Add(name);
            m.TypeChain.Add("PartModule");
            m.Config.AddValue("name", name);
            for (int i = 0; i < kv.Length; i += 2) m.Config.AddValue(kv[i], kv[i + 1]);
            return m;
        }

        private static PartParityStateModule F86Wing(int index = 0, params string[] more) => Mod(index, Wing, new[]
        {
            "flapName", "obj_flap", "flapMax", "40", "leadingEdgeTopName", "leading_edge_top",
            "leadingEdgeTopRetractedName", "top_in", "leadingEdgeTopExtendedName", "top_out",
            "allowInvertOnLeft", "True",
        }.Concat(more).ToArray());

        private static PartParityStatePart Part(string name, params PartParityStateModule[] modules)
        {
            var p = new PartParityStatePart { Name = name };
            p.Modules.AddRange(modules);
            return p;
        }

        private static PartParityCaseKey Base(PartParityStatePart p)
            => new PartParityCaseKey { Part = p.Name, Source = "Firespitter", Skin = "default" };

        private static PartParityStateEnumeration States(PartParityStatePart p) => PartParityStateRules.Enumerate(p, Base(p));

        private static string[] Words(PartParityStateEnumeration r) => r.Cases.Select(k => k.State + "/" + k.Context).ToArray();

        // ----- which cases -----

        [Fact]
        public void AWing_HasAFlapAndASlat_EachRightAndLeft()
        {
            PartParityStateEnumeration r = States(Part("FSfighterJetWing", F86Wing()));
            Assert.Equal(new[]
            {
                "deployed-m0p0/alone", "deployed-m0p0l/alone", "deployed-m0p1/alone", "deployed-m0p1l/alone",
            }, Words(r));
            Assert.All(r.Cases, k => Assert.Equal(PartParityStateRules.FamilyModulePose, k.StateOption.Family));
            Assert.All(r.Cases, k => Assert.True(k.StateOption.ActionIsKspAction));
            Assert.Equal(new[] { 0, 0, 1, 1 }, r.Cases.Select(k => k.StateOption.Pose.Ordinal));
            Assert.Equal(new[] { false, true, false, true }, r.Cases.Select(k => k.StateOption.Pose.Left));
            Assert.Equal(new[] { 40f, 40f, 1f, 1f }, r.Cases.Select(k => k.StateOption.Pose.Target));
            Assert.Equal(new[] { "extendFlapAction", "extendFlapAction", "toggleLeadingEdgeAction", "toggleLeadingEdgeAction" },
                r.Cases.Select(k => k.StateOption.Action));
            Assert.Empty(r.Exclusions);
            Assert.Equal(4, r.Cases.Select(TestCommandPartParitySweep.CaseId).Distinct().Count());
            Assert.StartsWith("fsfighterjetwing--default--deployed-m0p1l--", TestCommandPartParitySweep.CaseId(r.Cases[3]));
        }

        [Fact]
        public void AWingThatNeverMirrors_HasNoLeftCase()
        {
            PartParityStateModule wing = F86Wing();
            wing.Config.SetValue("allowInvertOnLeft", "False");
            Assert.Equal(new[] { "deployed-m0p0/alone", "deployed-m0p1/alone" }, Words(States(Part("w", wing))));
        }

        [Theory]
        [InlineData("FSairBrake", "45", "toggleAirBrakeAction")]
        [InlineData("FSVTOLrotator", "90", "toggleVTOLAction")]
        public void AnAirBrakeAndATiltingEngine_AreOnePlainDeployedCase(string module, string angle, string action)
        {
            PartParityStateEnumeration r = States(Part("p", Mod(0, "ModuleEngines"), Mod(1, module, "targetPartObject", "obj", "deployedAngle", angle)));
            PartParityCaseKey k = r.Cases.Single(c => c.StateOption.Family == PartParityStateRules.FamilyModulePose);
            Assert.Equal("deployed/alone", k.State + "/" + k.Context);
            Assert.Equal((1, 0, action, angle), (k.StateOption.ModuleIndex, k.StateOption.Pose.Ordinal, k.StateOption.Action,
                PartParityPoseRules.F(k.StateOption.Pose.Target)));
            Assert.True(k.StateOption.Pose.Press.NeedsActiveVessel);
        }

        [Fact]
        public void AStarshipFlap_IsPressedByItsAction_FromStowed()
        {
            PartParityStateOption o = States(Part("p", Mod(0, ModPartModuleTable.StarshipFlapModuleName,
                "transformName", "ActuateMesh"))).Cases.Single(c => c.StateOption.Family == PartParityStateRules.FamilyModulePose).StateOption;
            Assert.Equal(("ToggleDeployAction", true, 50f), (o.Action, o.ActionIsKspAction, o.Pose.Target));
            Assert.Equal(new[] { "deploy=False", "deployAngle=50" },
                PartParityPoseRules.AuthoredValues(o).Select(v => v.Key + "=" + v.Value));
        }

        // The tower part's six modules: a case each, none for the speeds, and the ordinals count both.
        [Fact]
        public void ATowerArm_IsSentHalfItsWay_ByItsSlider()
        {
            string tower = ModPartModuleTable.StarshipTowerModuleName;
            List<PartParityStateOption> cases = States(Part("p",
                    Mod(0, tower, "AnimationName", "Trolleys", "MaxExtension", "65"),
                    Mod(1, tower, "AnimationName", "Right", "MaxExtension", "113.5")))
                .Cases.Where(c => c.StateOption.Family == PartParityStateRules.FamilyModulePose).Select(c => c.StateOption).ToList();
            Assert.Equal(new[] { (0, 32.5f), (2, 56.75f) }, cases.Select(o => (o.Pose.Ordinal, o.Pose.Target)));
            Assert.All(cases, o => Assert.Equal(("ExtensionLimit", false), (o.Action, o.ActionIsKspAction)));
            Assert.Equal(new[] { "ExtensionLimit=0" },
                PartParityPoseRules.AuthoredValues(cases[0]).Select(v => v.Key + "=" + v.Value));
        }

        // Both controllers of the tower, each with its pair of arms or pushers, and no other module.
        [Fact]
        public void ATowerArm_StartsAtRest_WithItsControllersHeld()
        {
            PartParityPosePress press = PartParityPoseRules.FindPress(ModPartModuleTable.StarshipTowerModuleName, "ExtensionLimit");
            var part = new ConfigNode("PART");
            foreach (string name in new[] { "ModuleSLEController", ModPartModuleTable.StarshipTowerModuleName, "ModuleSLEController" })
                part.AddNode("MODULE").AddValue("name", name);
            part.GetNodes("MODULE")[2].AddValue("CurrentOpenCloseLimit", "0");
            Assert.Equal(2, PartParityPoseRules.HoldDriver(part, press));
            Assert.Equal(new[] { "5", null, "5" }, part.GetNodes("MODULE").Select(m => m.GetValue("CurrentOpenCloseLimit")));
            Assert.True(press.StandsAtTargetOnLoad);
            Assert.Equal(0, PartParityPoseRules.HoldDriver(part, PartParityPoseRules.FindPress(Brake, "targetAngle")));
        }

        [Fact]
        public void AFerramSurface_IsPressedAsAFlapAndAsASpoiler()
        {
            PartParityStateEnumeration r = States(Part("elevon2", Mod(0, Ferram, "transformName", "obj_ctrlSrf", "maxdeflectFlap", "15")));
            Assert.Equal(new[] { "deployed-m0p0/alone", "deployed-m0p0spoiler/alone" }, Words(r));
            Assert.Equal(new[] { 15f, -15f }, r.Cases.Select(k => k.StateOption.Pose.Target));
            Assert.Equal(new[] { "IncreaseDeflect", "ActivateSpoiler" }, r.Cases.Select(k => k.StateOption.Action));
            Assert.All(r.Cases, k => Assert.True(k.StateOption.Pose.Press.NeedsControl));
            Assert.Equal("AoAdesiredFlap=0 isFlap=True isSpoiler=False flapDeflectionLevel=0", Authored(r.Cases[0].StateOption));
            Assert.Equal("AoAdesiredFlap=0 isFlap=False isSpoiler=True flapDeflectionLevel=0", Authored(r.Cases[1].StateOption));
        }

        private sealed class SpoilerStub
        {
            internal double desired;
            private double AoAdesiredFlap => desired;
        }

        [Fact]
        public void AFerramSpoilersPress_IsSeenByTheRefusedPressCheck_ThoughNoKspFieldChanges()
        {
            PartParityPoseOption o = States(Part("elevon2", Mod(0, Ferram, "transformName", "obj_ctrlSrf", "maxdeflectFlap", "15")))
                .Cases[1].StateOption.Pose;
            var module = new SpoilerStub();
            string before = PartParityPoseRules.DescribeTarget(module, o);
            Assert.True(PartParityStateWave.PressRefused(before, PartParityPoseRules.DescribeTarget(module, o), false, false));
            module.desired = -15.0;
            Assert.False(PartParityStateWave.PressRefused(before, PartParityPoseRules.DescribeTarget(module, o), false, false));
        }

        [Fact]
        public void AnOrdinalCountsThePosesOfTheModulesBefore()
        {
            PartParityStateEnumeration r = States(Part("p", F86Wing(),
                Mod(1, Brake, "targetPartObject", "obj", "deployedAngle", "45")));
            Assert.Equal("deployed-m1p2/alone", Words(r).Last());
        }

        [Fact]
        public void APoseWhoseTransformTheModelLacks_IsExcluded_AndOneTheConfigDoesNotName_DoesNotExist()
        {
            PartParityStatePart wing = Part("w", F86Wing());
            wing.HasTransform = n => n != "top_out";
            PartParityStateEnumeration r = States(wing);
            Assert.Equal(new[] { "deployed-m0p0/alone", "deployed-m0p0l/alone" }, Words(r));
            Assert.Equal(new[] { "no-pose" }, r.Exclusions.Select(e => e.Reason));

            PartParityStateModule bare = Mod(0, Wing, "flapMax", "40");
            r = States(Part("w", bare));
            Assert.Empty(r.Cases);
            Assert.Empty(r.Exclusions);
        }

        [Fact]
        public void APoseThePressCannotMove_IsExcluded()
        {
            PartParityStateEnumeration r = States(Part("b", Mod(0, Brake, "targetPartObject", "obj", "deployedAngle", "0")));
            Assert.Empty(r.Cases);
            Assert.Equal(new[] { "no-control" }, r.Exclusions.Select(e => e.Reason));
        }

        [Fact]
        public void EveryPoseTheRecorderKeeps_HasAPress()
        {
            int poses = 0;
            foreach (string name in new[] { Wing, Brake, Tilt, Ferram, ModPartModuleTable.StarshipFlapModuleName, ModPartModuleTable.StarshipTowerModuleName,
                         ModPartModuleTable.AquaticEngineModuleName })
                foreach (ModPoseRow pose in ModPartModuleTable.RowsOf(name).Single(r => r.family == ModPartStateFamily.Pose).poses
                             .Where(p => p.kind != ModPoseKind.ClipSpeed))
                {
                    poses++;
                    Assert.NotNull(PartParityPoseRules.FindPress(name, pose.targetField));
                }
            Assert.Equal(PartParityPoseRules.Presses.Count(p => p.Word == null), poses);
        }

        // ----- the motion sweep -----

        [Fact]
        public void TheMotionSweep_PressesTheSameCases()
        {
            PartParityStatePart p = Part("FSfighterJetWing", F86Wing());
            PartParityMotionEnumeration r = PartParityMotionRules.Enumerate(p, Base(p));
            Assert.Equal(new[]
            {
                "motion-deployed-m0p0/alone", "motion-deployed-m0p0l/alone", "motion-deployed-m0p1/alone", "motion-deployed-m0p1l/alone",
            }, r.Cases.Select(k => k.State + "/" + k.Context));
            Assert.All(r.Cases, k => Assert.Equal((PartParityMotionRules.FamilyModulePose, PartParityMotionRules.KindPose),
                (k.MotionOption.Family, k.MotionOption.Kind)));
            Assert.All(r.Cases, k => Assert.NotNull(k.MotionOption.StateOption.Pose));
            Assert.Contains("module-pose", PartParityMotionRules.ArgWords);
        }

        // ----- where the part starts -----

        private static string Authored(PartParityStateOption o)
            => string.Join(" ", PartParityPoseRules.AuthoredValues(o).Select(v => v.Key + "=" + v.Value));

        [Fact]
        public void AWingStarts_AtRest_OnItsSide_WithTheSpeedRuleOff()
        {
            List<PartParityCaseKey> k = States(Part("w", F86Wing())).Cases;
            Assert.Equal("flapTarget=0 positionOnVesselSet=True wingIsPointingLeft=False leadingEdgeExtended=False autoDeployLeadingEdge=False",
                Authored(k[0].StateOption));
            Assert.Equal("flapTarget=0 positionOnVesselSet=True wingIsPointingLeft=True leadingEdgeExtended=False autoDeployLeadingEdge=False",
                Authored(k[3].StateOption));
        }

        [Fact]
        public void ATiltingEngineStarts_WithItsInversionWorkedOut()
            => Assert.Equal("targetAngle=0 invertSet=True invertRotation=False", Authored(States(Part("e",
                Mod(0, Tilt, "targetPartObject", "rotator", "deployedAngle", "90"))).Cases[0].StateOption));

        // ----- the press -----

        [Fact]
        public void AFlapIsPressedToItsLastStep_AToggleOnce()
        {
            float target = 0f;
            int calls = 0;
            Assert.Equal(4, PartParityPoseRules.PressUntilStill(true, () => target, () => { calls++; target = Math.Min(40f, target + 10f); }));
            Assert.Equal((40f, 5), (target, calls));

            target = 0f;
            calls = 0;
            Assert.Equal(1, PartParityPoseRules.PressUntilStill(false, () => target, () => { calls++; target = target == 0f ? 45f : 0f; }));
            Assert.Equal((45f, 1), (target, calls));

            Assert.Equal(0, PartParityPoseRules.PressUntilStill(true, () => 0f, () => { }));
            Assert.Equal(0, PartParityPoseRules.PressUntilStill(true, () => null, () => { }));
            target = 0f;
            Assert.Equal(PartParityPoseRules.MaxPresses, PartParityPoseRules.PressUntilStill(true, () => target, () => target += 1f));
        }

        // ----- done -----

        private static PartParityPoseSample At(double ut, double x)
            => new PartParityPoseSample { UT = ut, Position = new[] { x, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };

        private static List<PartParityPoseSample> Run(double fps, double moveSeconds, double totalSeconds)
        {
            var samples = new List<PartParityPoseSample>();
            for (int i = 0; i / fps <= totalSeconds + 1e-9; i++) samples.Add(At(100.0 + i / fps, Math.Min(1.0, i / fps / moveSeconds)));
            return samples;
        }

        [Fact]
        public void APose_IsDoneWhenItLeftItsRestAndStandsStill()
        {
            Assert.Equal(102.0, PartParityPoseRules.StoppedAtUT(Run(20.0, 2.0, 2.5)), 6);
            Assert.True(double.IsNaN(PartParityPoseRules.StoppedAtUT(Run(20.0, 2.0, 2.4))));
            Assert.True(double.IsNaN(PartParityPoseRules.StoppedAtUT(new[] { At(100.0, 0.0), At(105.0, 0.0) })));
            Assert.True(double.IsNaN(PartParityPoseRules.StoppedAtUT(new[] { At(100.0, 0.0) })));
            Assert.True(double.IsNaN(PartParityPoseRules.StoppedAtUT(null)));

            Assert.True(PartParityPoseRules.Reached(102.0, 39.995, 40.0));
            Assert.False(PartParityPoseRules.Reached(102.0, 30.0, 40.0));
            Assert.False(PartParityPoseRules.Reached(double.NaN, 40.0, 40.0));
            Assert.True(PartParityPoseRules.Reached(102.0, double.NaN, 40.0));

            var o = new PartParityStateOption { Family = PartParityStateRules.FamilyModulePose, State = PartParityStateRules.StateDeployed, Action = "a" };
            Assert.True(PartParityStateRules.StateReached(o, new PartParityStateObservation { PoseAtTarget = true }));
            Assert.False(PartParityStateRules.StateReached(o, new PartParityStateObservation { PoseAtTarget = false }));
            Assert.False(PartParityStateRules.StateReached(o, new PartParityStateObservation()));
        }

        [Fact]
        public void TheFrameRateOfTheMove_IsReadAndSaysWhatItDoesToTheDuration()
        {
            Assert.Equal(20.0, PartParityPoseRules.FramesPerSecond(Run(20.0, 2.0, 2.5), 102.0), 6);
            Assert.True(double.IsNaN(PartParityPoseRules.FramesPerSecond(Run(20.0, 2.0, 2.5), double.NaN)));
            Assert.Equal("pose FSwing.flapTarget moved for 4.444s at 30 frames a game second, steps=frame replay=60 expectedDurationRatio=0.5",
                PartParityPoseRules.DescribeFrameRate(PartParityPoseRules.FindPress(Wing, "flapTarget"), 30.0, 4.4444));
            Assert.Equal("pose FSairBrake.targetAngle moved for 0.9s at 30 frames a game second, steps=tick",
                PartParityPoseRules.DescribeFrameRate(PartParityPoseRules.FindPress(Brake, "targetAngle"), 30.0, 0.9));
            Assert.Equal("pose-frame-rate:29.5", PartParityPoseRules.FrameRateFlag(29.5));
            Assert.Equal(1.8, PartParityPoseRules.RunSeconds(90.0, 50.0), 6);
            Assert.True(double.IsNaN(PartParityPoseRules.RunSeconds(90.0, 0.0)));
        }
    }
}
