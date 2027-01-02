using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for <see cref="GhostVisualBuilder.TryParseSnapshotPartBaseline"/> — the pure
    /// snapshot-module reader behind the M1 ghost build-time baseline. ConfigNode in,
    /// POCO out: no Unity access, so every family is directly testable here.
    ///
    /// The whole point of the nullable fields is that "key absent / unparseable" must be
    /// indistinguishable from pre-M1 behaviour, so a good half of these cells assert
    /// absence rather than a value.
    /// </summary>
    public class SnapshotBaselineParserTests
    {
        private static ConfigNode PartWithModules(
            params (string moduleName, (string key, string value)[] kv)[] modules)
        {
            VesselSnapshotBuilder builder = VesselSnapshotBuilder.ProbeShip("BaselineProbe");
            for (int i = 0; i < modules.Length; i++)
                builder.AddModuleToPart(0, modules[i].moduleName, modules[i].kv);
            return builder.Build().GetNodes("PART")[0];
        }

        private static (string, (string, string)[]) Module(
            string name, params (string, string)[] kv) => (name, kv);

        #region Nothing to read

        [Fact]
        public void NullPartNode_ReturnsNull()
        {
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(null));
        }

        [Fact]
        public void PartWithNoModules_ReturnsNull()
        {
            ConfigNode partNode = PartWithModules();

            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        [Fact]
        public void ModulesWithNoRecognizedKeys_ReturnsNull()
        {
            // A module the parser knows nothing about, and a known module missing the key
            // it cares about. Both must leave the ghost on its prefab/stow baseline.
            ConfigNode partNode = PartWithModules(
                Module("ModuleCommand", ("controlSrcStatusText", "Fully Powered")),
                Module("ModuleLight"));

            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        [Fact]
        public void MalformedValues_ParseToNoOpinionWithoutThrowing()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleDeployableSolarPanel", ("deployState", "WOBBLY")),
                Module("ModuleWheelDeployment", ("stateString", "Sideways")),
                Module("ModuleAnimationGroup", ("isDeployed", "kinda")),
                Module("ModuleColorChanger", ("animState", "0.00286630238")));

            // deployState present-but-garbage still counts as "this part has a dedicated
            // animate handler", but no family gets an opinion, so the whole baseline is null.
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        #endregion

        #region Deployables / gear

        [Theory]
        [InlineData("EXTENDED", true)]
        [InlineData("RETRACTED", false)]
        public void DeployState_EndpointsParse(string deployState, bool expected)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleDeployableSolarPanel", ("deployState", deployState)));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(expected, baseline.deployableExtended);
        }

        [Theory]
        [InlineData("EXTENDING")]
        [InlineData("RETRACTING")]
        [InlineData("BROKEN")]
        public void DeployState_MidTravelOrBroken_NoOpinion(string deployState)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleDeployableAntenna", ("deployState", deployState)),
                // Second family so the baseline object itself is non-null and the
                // assertion is about deployableExtended, not about HasAnyBaseline.
                Module("ModuleLight", ("isOn", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.False(baseline.deployableExtended.HasValue);
        }

        [Fact]
        public void DeployState_ReadFromAnySubclassNodeName()
        {
            // ModuleDeployablePart is abstract; mods ship their own subclass names.
            // The parser matches on the persisted KEY, not the class name.
            ConfigNode partNode = PartWithModules(
                Module("SomeModdedDeployableThing", ("deployState", "EXTENDED")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.deployableExtended);
        }

        [Theory]
        [InlineData("Deployed", true)]
        [InlineData("Retracted", false)]
        public void GearStateString_EndpointsParse(string stateString, bool expected)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleWheelDeployment", ("stateString", stateString)));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(expected, baseline.gearDeployed);
        }

        [Fact]
        public void GearStateString_MidTravel_NoOpinion()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleWheelDeployment", ("stateString", "Deploying")),
                Module("ModuleLight", ("isOn", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.False(baseline.gearDeployed.HasValue);
        }

        #endregion

        #region Cargo bays and standalone animations

        [Fact]
        public void CargoBay_PairedNodeAtDeployModuleIndex_ResolvesAgainstClosedPosition()
        {
            // Snapshot MODULE order mirrors part.Modules order, so DeployModuleIndex
            // indexes straight into it. Index 1 is the SECOND animation here — proving
            // the paired node wins over "first ModuleAnimateGeneric".
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "0")),
                Module("ModuleAnimateGeneric", ("animTime", "1")),
                Module("ModuleCargoBay"));

            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                partNode, cargoBayClosedPosition: 0f, cargoDeployModuleIndex: 1);

            Assert.NotNull(baseline);
            // closedPosition 0 → closed at animTime≈0, open at animTime≈1.
            Assert.True(baseline.cargoBayOpen);
            // The cargo pairing consumes the animation: no standalone opinion.
            Assert.False(baseline.animateGenericDeployed.HasValue);
        }

        [Fact]
        public void CargoBay_InvertedClosedPosition_ResolvesTheOtherWay()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "1")),
                Module("ModuleCargoBay"));

            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                partNode, cargoBayClosedPosition: 1f, cargoDeployModuleIndex: -1);

            Assert.NotNull(baseline);
            // closedPosition 1 → closed at animTime≈1.
            Assert.False(baseline.cargoBayOpen);
        }

        [Fact]
        public void CargoBay_MidTravelAnimTime_NoOpinion()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "0.5")),
                Module("ModuleCargoBay"));

            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                partNode, cargoBayClosedPosition: 0f);

            Assert.Null(baseline);
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("0.995", true)]
        [InlineData("0", false)]
        [InlineData("0.005", false)]
        public void StandaloneAnimateGeneric_EndpointsParse(string animTime, bool expected)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", animTime)));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(expected, baseline.animateGenericDeployed);
        }

        [Fact]
        public void StandaloneAnimateGeneric_MidTravel_NoOpinion()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "0.4")));

            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        [Fact]
        public void StandaloneAnimateGeneric_SuppressedByDedicatedHandler()
        {
            // Mirror of FlightRecorder.HasDedicatedAnimateHandler: a part whose animation
            // belongs to a ladder / animation group / aero surface must not ALSO get a
            // standalone AnimateGeneric opinion, or the two would fight over the single
            // DeployableGhostInfo the part owns.
            ConfigNode partNode = PartWithModules(
                Module("RetractableLadder"),
                Module("ModuleAnimateGeneric", ("animTime", "1")));

            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        [Theory]
        [InlineData("ModuleAeroSurface", "True", true)]
        [InlineData("ModuleAeroSurface", "False", false)]
        [InlineData("ModuleControlSurface", "True", true)]
        [InlineData("ModuleControlSurface", "False", false)]
        public void SurfaceDeploy_PersistedDeployParses(string moduleName, string deploy, bool expected)
        {
            // GHOST-AIRBRAKE-START-NOT-DEPLOYED: a craft saved with its airbrakes out persists
            // deploy = True (stock ModuleControlSurface.deploy is isPersistant), so a ghost built
            // from that snapshot must spawn deployed instead of folding out from stowed.
            ConfigNode partNode = PartWithModules(
                Module(moduleName, ("deploy", deploy), ("aeroDeployAngle", "70")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(expected, baseline.surfaceDeployed);
        }

        [Theory]
        [InlineData("0", "20", false)]     // aeroDeployAngle leads: zero moves nothing
        [InlineData("0.4", "20", false)]
        [InlineData("70", "0", true)]      // deployAngle is not believed when aeroDeployAngle is finite
        [InlineData("NaN", "0", false)]    // unresolved aeroDeployAngle: deployAngle decides
        [InlineData("NaN", "NaN", true)]   // no finite angle: no veto, as on the live side
        public void SurfaceDeploy_InvisibleDeployAngleVetoesToStowed(
            string aeroDeployAngle, string deployAngle, bool expected)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAeroSurface", ("deploy", "True"),
                    ("aeroDeployAngle", aeroDeployAngle), ("deployAngle", deployAngle)));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(expected, baseline.surfaceDeployed);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("sometimes")]
        public void SurfaceDeploy_AbsentOrUnparseable_NoOpinion(string deploy)
        {
            ConfigNode partNode = deploy == null
                ? PartWithModules(Module("ModuleAeroSurface", ("aeroDeployAngle", "70")))
                : PartWithModules(Module("ModuleAeroSurface", ("deploy", deploy)));

            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode));
        }

        [Fact]
        public void SurfaceDeploy_BesideTheWingsFold_EachKeepsItsOwnState()
        {
            string[] States(SnapshotPartBaseline b) => b.deployModuleStates?.ConvertAll(s => s.Key + "=" + s.Value).ToArray();

            SnapshotPartBaseline folded = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleAeroSurface", ("deploy", "True")),
                Module("ModuleAnimateGeneric", ("animTime", "0"))));
            Assert.True(folded.surfaceDeployed);
            Assert.Equal(false, folded.animateGenericDeployed);
            Assert.Equal(new[] { "0=True", "1=False" }, States(folded));

            // By module index, whichever comes first; an elevon that saved no deploy has no opinion.
            Assert.Equal(new[] { "0=True", "2=False" }, States(GhostVisualBuilder.TryParseSnapshotPartBaseline(
                PartWithModules(Module("ModuleAnimateGeneric", ("animTime", "1")), Module("ModuleLiftingSurface", ("x", "1")),
                    Module("ModuleControlSurface", ("deploy", "False"))))));
            Assert.Equal(new[] { "1=True" }, States(GhostVisualBuilder.TryParseSnapshotPartBaseline(
                PartWithModules(Module("ModuleControlSurface", ("x", "1")), Module("ModuleAnimateGeneric", ("animTime", "1"))))));

            // Beside a gear the animation is the gear's, as the recorder has it.
            Assert.Null(States(GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleWheelDeployment", ("stateString", "Deployed")), Module("ModuleControlSurface", ("deploy", "True")),
                Module("ModuleAnimateGeneric", ("animTime", "1"))))));
        }

        [Fact]
        public void SurfaceDeploy_BesideABayAndASecondDoor_IsInTheList()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "1")), Module("ModuleAnimateGeneric", ("animTime", "1")),
                Module("ModuleControlSurface", ("deploy", "True")), Module("ModuleCargoBay")),
                cargoBayClosedPosition: 0f, cargoDeployModuleIndex: 0);
            Assert.True(b.cargoBayOpen);
            Assert.Equal(new[] { "1=True", "2=True" }, b.deployModuleStates.ConvertAll(s => s.Key + "=" + s.Value).ToArray());
            // The bay's own animation alone: the part has one info, which is not the surface's.
            b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleAnimateGeneric", ("animTime", "1")), Module("ModuleControlSurface", ("deploy", "True")),
                Module("ModuleCargoBay")), cargoBayClosedPosition: 0f, cargoDeployModuleIndex: 0);
            Assert.Null(b.deployModuleStates);
        }

        [Fact]
        public void SurfaceDeploy_AeroSurfaceWinsOverControlSurface()
        {
            // The builder poses the aero surface's info when a part carries both, so the
            // aero surface's deploy must be the one read, whatever the module order.
            ConfigNode partNode = PartWithModules(
                Module("ModuleControlSurface", ("deploy", "False")),
                Module("ModuleAeroSurface", ("deploy", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.surfaceDeployed);
        }

        [Theory]
        [InlineData("ModuleDeployableSolarPanel", "deployState", "EXTENDING")]
        [InlineData("ModuleDeployableSolarPanel", "deployState", "BROKEN")]
        [InlineData("ModuleWheelDeployment", "stateString", "Deploying")]
        [InlineData("RetractableLadder", "StateName", "Extending")]
        [InlineData("ModuleAnimationGroup", "isDeployed", "kinda")]
        public void SurfaceDeploy_DroppedWhenAnEarlierFamilyOwnsTheDeployableInfo(
            string moduleName, string key, string value)
        {
            // An earlier family takes the part's one DeployableGhostInfo even when it has no
            // opinion of its own, so the surface's deploy must not pose that family's info.
            ConfigNode partNode = PartWithModules(
                Module(moduleName, (key, value)),
                Module("ModuleControlSurface", ("deploy", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.True(baseline == null || !baseline.surfaceDeployed.HasValue);
        }

        [Fact]
        public void SurfaceDeploy_SeveralSurfaces_KeepTheirOwnState()
        {
            SnapshotPartBaseline two = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleAeroSurface", ("deploy", "True")),
                Module("ModuleLiftingSurface", ("x", "1")),
                Module("ModuleAeroSurface", ("deploy", "False"))));
            Assert.Equal(new[] { "0=True", "2=False" },
                two.deployModuleStates.ConvertAll(s => s.Key + "=" + s.Value).ToArray());

            SnapshotPartBaseline one = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartWithModules(
                Module("ModuleAeroSurface", ("deploy", "True"))));
            Assert.Null(one.deployModuleStates);
        }

        [Fact]
        public void SurfaceDeploy_DroppedOnACargoBayPart()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAeroSurface", ("deploy", "True")));

            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                partNode, cargoBayClosedPosition: 0f);

            Assert.True(baseline == null || !baseline.surfaceDeployed.HasValue);
        }

        [Fact]
        public void TryClassifySnapshotSurfaceDeploy_NullNode_NoOpinion()
        {
            Assert.False(PartStateSeeder.TryClassifySnapshotSurfaceDeploy(null, out bool deployed));
            Assert.False(deployed);
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("0", false)]
        public void StandaloneAnimateGeneric_BesideAnimateHeat_KeepsItsOpinion(string animTime, bool deployed)
        {
            // A jet engine's thrust reverser (JetEngine / turboFanSize2): ModuleAnimateHeat owns
            // only its heat clip, so it does not suppress the reverser's standalone read, the
            // same as FlightRecorder.HasDedicatedAnimateHandler (todo THRUST-REVERSER-NOT-RECORDED).
            ConfigNode partNode = PartWithModules(
                Module("ModuleEnginesFX"),
                Module("ModuleAnimateHeat"),
                Module("ModuleAnimateGeneric", ("animTime", animTime)));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(deployed, baseline.animateGenericDeployed);
            Assert.Equal(deployed,
                GhostPlaybackLogic.ResolveSnapshotBaselineActions(baseline).deployableTarget);
        }

        [Fact]
        public void AnimationGroup_IsDeployedParses()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleAnimationGroup", ("isDeployed", "True")),
                Module("ModuleAnimateGeneric", ("animTime", "0")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.animationGroupDeployed);
            Assert.False(baseline.animateGenericDeployed.HasValue);
        }

        #endregion

        #region Parachutes

        [Theory]
        [InlineData("STOWED")]
        [InlineData("ACTIVE")]
        [InlineData("SEMIDEPLOYED")]
        [InlineData("DEPLOYED")]
        [InlineData("CUT")]
        public void ParachutePersistentState_AllFiveStatesCarriedVerbatim(string persistentState)
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleParachute", ("persistentState", persistentState), ("animTime", "0")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(persistentState, baseline.parachutePersistentState);
        }

        [Fact]
        public void ParachutePersistentState_NormalizedToUpperCase()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleParachute", ("persistentState", " semideployed ")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal("SEMIDEPLOYED", baseline.parachutePersistentState);
        }

        #endregion

        #region Lights

        [Fact]
        public void ModuleLight_PowerBlinkAndRateAllParse()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleLight",
                    ("isOn", "True"), ("isBlinking", "True"), ("blinkRate", "2.5")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.lightOn);
            Assert.True(baseline.lightBlinking);
            Assert.Equal(2.5f, baseline.lightBlinkRate);
        }

        [Fact]
        public void ModuleLight_ZeroBlinkRate_NoOpinion()
        {
            // Playback substitutes 1 Hz for a non-positive rate; carrying 0 as an opinion
            // would only overwrite a good rate with a bad one.
            ConfigNode partNode = PartWithModules(
                Module("ModuleLight", ("isOn", "False"), ("blinkRate", "0")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.False(baseline.lightOn);
            Assert.False(baseline.lightBlinkRate.HasValue);
        }

        [Fact]
        public void ColorChanger_AnimStateParsesWhenPartHasNoModuleLight()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleColorChanger", ("animState", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.colorChangerOn);
        }

        [Fact]
        public void ColorChanger_SuppressedWhenPartAlsoHasModuleLight()
        {
            // PartStateSeeder.SeedLights only treats a ColorChanger as a cabin light when
            // the part carries no ModuleLight; the baseline mirrors that so one lamp is
            // never described twice.
            ConfigNode partNode = PartWithModules(
                Module("ModuleLight", ("isOn", "False")),
                Module("ModuleColorChanger", ("animState", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.False(baseline.colorChangerOn.HasValue);
            Assert.False(baseline.lightOn);
        }

        #endregion

        #region Robotic ordinal walk

        /// <summary>
        /// The persisted key set a REAL hinge MODULE node carries, verbatim from
        /// `GameData/SquadExpansion/Serenity/Ships/SPH/Val-Thopter.craft` — note the
        /// presence of `targetAngle` and the ABSENCE of `currentAngle`, which is the whole
        /// point: `currentAngle` is a plain [KSPField] and never reaches a snapshot.
        /// </summary>
        private static (string, (string, string)[]) RealHingeModule(string targetAngle = "-45")
            => Module("ModuleRoboticServoHinge",
                ("softMinMaxAngles", "(-75, -15)"),
                ("targetAngle", targetAngle),
                ("mirrorRotation", "False"),
                ("traverseVelocity", "180"),
                ("hingeDamping", "100"),
                ("previousTargetAngle", targetAngle),
                ("servoIsLocked", "False"),
                ("servoIsMotorized", "True"),
                ("servoMotorIsEngaged", "True"),
                ("launchPosition", targetAngle),
                ("servoTransformPosition", "0,0,0"),
                ("servoTransformRotation", "-0.382683456,0,0,0.923879504"));

        /// <summary>
        /// The persisted key set a REAL rotor MODULE node carries, verbatim from
        /// `Kerbodyne Rotodyne.craft`. `rpmLimit = 460` is the trap: it is a SETTING, and
        /// reading it made every rotor ghost spin at its limit from spawn.
        /// </summary>
        private static (string, (string, string)[]) RealRotorModule()
            => Module("ModuleRoboticServoRotor",
                ("rpmLimit", "460"),
                ("rotateCounterClockwise", "False"),
                ("inverted", "False"),
                ("ratcheted", "0"),
                ("brakePercentage", "100"),
                ("servoIsLocked", "False"),
                ("servoIsMotorized", "True"),
                ("servoMotorIsEngaged", "True"),
                ("launchPosition", "460"),
                ("servoMotorLimit", "100"),
                ("servoTransformPosition", "0,0,1.36598093E-08"),
                ("servoTransformRotation", "0,0,0,1"));

        /// <summary>
        /// A piston's persisted key set. No stock craft ships a piston, so this is derived
        /// from the decompiled [KSPAxisField(isPersistant = true)] / [KSPField] split on
        /// `Expansions.Serenity.ModuleRoboticServoPiston` + `BaseServo`, in the same shape
        /// the hinge above proves the game actually writes.
        /// </summary>
        private static (string, (string, string)[]) RealPistonModule(string targetExtension = "0.75")
            => Module("ModuleRoboticServoPiston",
                ("softMinMaxExtension", "(0, 1.5)"),
                ("targetExtension", targetExtension),
                ("traverseVelocity", "1"),
                ("pistonDamping", "100"),
                ("servoIsLocked", "False"),
                ("servoIsMotorized", "True"),
                ("servoMotorIsEngaged", "True"),
                ("launchPosition", targetExtension),
                ("servoTransformPosition", "0,0.75,0"),
                ("servoTransformRotation", "0,0,0,1"));

        [Fact]
        public void RoboticOrdinals_CountOnlyRoboticModules()
        {
            // [ModuleLight, hinge, ModuleCommand, piston] → hinge is robotic ordinal 0
            // and piston ordinal 1: the non-robotic modules in between must not shift the
            // numbering, because the recorder counts the same way
            // (FlightRecorder.CacheRoboticModules).
            ConfigNode partNode = PartWithModules(
                Module("ModuleLight", ("isOn", "False")),
                RealHingeModule("42.5"),
                Module("ModuleCommand", ("controlSrcStatusText", "Fully Powered")),
                RealPistonModule("0.75"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.NotNull(baseline.roboticPoses);
            Assert.Equal(2, baseline.roboticPoses.Count);
            Assert.Equal(0, baseline.roboticPoses[0].ordinal);
            Assert.Equal("ModuleRoboticServoHinge", baseline.roboticPoses[0].moduleName);
            Assert.Equal(42.5f, baseline.roboticPoses[0].value);
            Assert.Equal(1, baseline.roboticPoses[1].ordinal);
            Assert.Equal("ModuleRoboticServoPiston", baseline.roboticPoses[1].moduleName);
            Assert.Equal(0.75f, baseline.roboticPoses[1].value);
        }

        [Fact]
        public void RoboticOrdinals_WheelModulesAdvanceTheOrdinalButGetNoPose()
        {
            // Wheel robotics ARE robotic-classified (IsRoboticModuleName), so the recorder
            // counts them. Their poses are deliberately not read — but skipping them
            // silently would slide every later servo's ordinal off by one.
            ConfigNode partNode = PartWithModules(
                Module("ModuleWheelSuspension", ("suspensionPos", "0.3")),
                Module("ModuleRoboticRotationServo", ("targetAngle", "17")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Single(baseline.roboticPoses);
            Assert.Equal(1, baseline.roboticPoses[0].ordinal);
            Assert.Equal("ModuleRoboticRotationServo", baseline.roboticPoses[0].moduleName);
            Assert.Equal(17f, baseline.roboticPoses[0].value);
        }

        [Fact]
        public void Hinge_RealPersistedNodeShape_ReadsTargetAngle()
        {
            // The whole persisted key set a real hinge writes: exactly one of them is a
            // pose in the unit ApplyRoboticPose wants, and the parser must pick THAT one
            // rather than traverseVelocity (a speed) or launchPosition (a launch setting).
            ConfigNode partNode = PartWithModules(RealHingeModule("-45"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(-45f, Assert.Single(baseline.roboticPoses).value);
        }

        [Fact]
        public void Piston_RealPersistedNodeShape_ReadsTargetExtensionNotTraverseVelocity()
        {
            // The live plan (currentPosition / position / targetPosition / traverseVelocity)
            // matches NOTHING a piston persists except traverseVelocity, so before the fix
            // every piston ghost posed to the traverse SPEED (1 m by default).
            ConfigNode partNode = PartWithModules(RealPistonModule("0.4"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(0.4f, Assert.Single(baseline.roboticPoses).value);
        }

        [Fact]
        public void RotationServo_RealPersistedNodeShape_ReadsTargetAngle()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleRoboticRotationServo",
                    ("softMinMaxAngles", "(0, 177)"),
                    ("allowFullRotation", "True"),
                    ("targetAngle", "112.5"),
                    ("traverseVelocity", "90"),
                    ("previousTargetAngle", "112.5"),
                    ("servoMotorIsEngaged", "True"),
                    ("launchPosition", "0")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(112.5f, Assert.Single(baseline.roboticPoses).value);
        }

        [Fact]
        public void Robotic_LiveOnlyKeys_ParseToNoBaseline()
        {
            // The negative statement the old fixtures hid: currentAngle / currentExtension /
            // currentRPM are the LIVE probe's primary keys and are plain [KSPField]s, so a
            // production snapshot never carries them. Authoring them must therefore produce
            // NOTHING — if this cell ever goes green with a pose, the snapshot side has
            // gone back to reading the live plan.
            ConfigNode partNode = PartWithModules(
                Module("ModuleRoboticServoHinge", ("currentAngle", "42.5")),
                Module("ModuleRoboticServoPiston", ("currentExtension", "0.75")),
                Module("ModuleRoboticServoRotor", ("currentRPM", "48.5")),
                Module("ModuleLight", ("isOn", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Null(baseline.roboticPoses);
        }

        [Fact]
        public void Robotic_TraverseVelocityAlone_IsNotAPose()
        {
            // traverseVelocity IS persisted on all three posed families and WAS the key the
            // piston fell through to. On its own it must read as no opinion.
            ConfigNode partNode = PartWithModules(
                Module("ModuleRoboticServoPiston", ("traverseVelocity", "1")),
                Module("ModuleRoboticServoHinge", ("traverseVelocity", "180")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.Null(baseline);
        }

        [Fact]
        public void Rotor_RealPersistedNodeShape_NoPoseAtAll()
        {
            // rpmLimit = 460 is right there in the node and must be ignored: it is the
            // rotor's LIMIT setting, not its spin. A parked helicopter on the pad would
            // otherwise replay with its rotors at full speed from frame one.
            ConfigNode partNode = PartWithModules(
                RealRotorModule(),
                Module("ModuleLight", ("isOn", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Null(baseline.roboticPoses);
            Assert.True(baseline.lightOn);
        }

        [Fact]
        public void Rotor_KeepsItsOrdinalEvenWithNoPose()
        {
            // Same rule the wheel families follow: a rotor is robotic-classified, so it
            // holds its ordinal or every later servo on the part slides off the recorder's
            // numbering.
            ConfigNode partNode = PartWithModules(
                RealRotorModule(),
                RealHingeModule("30"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(1, Assert.Single(baseline.roboticPoses).ordinal);
        }

        [Theory]
        [InlineData("ModuleRoboticServoHinge", "targetAngle")]
        [InlineData("ModuleRoboticRotationServo", "targetAngle")]
        [InlineData("ModuleRoboticServoPiston", "targetExtension")]
        public void SnapshotRoboticPoseKey_PosedFamilies(string moduleName, string expectedKey)
        {
            Assert.True(PartStateSeeder.TryResolveSnapshotRoboticPoseKey(
                moduleName, out string key));
            Assert.Equal(expectedKey, key);
        }

        [Theory]
        [InlineData("ModuleRoboticServoRotor")]
        [InlineData("ModuleWheelSuspension")]
        [InlineData("ModuleWheelSteering")]
        [InlineData("ModuleWheelMotor")]
        [InlineData("ModuleWheelMotorSteering")]
        [InlineData("ModuleCommand")]
        [InlineData("")]
        [InlineData(null)]
        public void SnapshotRoboticPoseKey_NoKeyFamilies(string moduleName)
        {
            Assert.False(PartStateSeeder.TryResolveSnapshotRoboticPoseKey(
                moduleName, out string key));
            Assert.Null(key);
        }

        [Fact]
        public void Robotic_NonFiniteValue_NoPose()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleRoboticServoHinge", ("targetAngle", "NaN")),
                Module("ModuleLight", ("isOn", "True")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Null(baseline.roboticPoses);
        }

        [Fact]
        public void Robotic_ZeroPose_IsARealOpinion()
        {
            // 0 is a genuine pose (fully retracted / at the servo's zero), not "no key".
            ConfigNode partNode = PartWithModules(RealHingeModule("0"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.Equal(0f, Assert.Single(baseline.roboticPoses).value);
        }

        #endregion

        #region Whole-part shape

        [Fact]
        public void RealisticPart_AllFamiliesReadInOnePass()
        {
            ConfigNode partNode = PartWithModules(
                Module("ModuleDeployableSolarPanel", ("deployState", "EXTENDED")),
                Module("ModuleWheelDeployment", ("stateString", "Deployed")),
                Module("ModuleParachute", ("persistentState", "SEMIDEPLOYED")),
                Module("ModuleLight", ("isOn", "True"), ("isBlinking", "False"), ("blinkRate", "1")),
                RealHingeModule("33"));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.deployableExtended);
            Assert.True(baseline.gearDeployed);
            Assert.Equal("SEMIDEPLOYED", baseline.parachutePersistentState);
            Assert.True(baseline.lightOn);
            Assert.False(baseline.lightBlinking);
            Assert.Equal(1f, baseline.lightBlinkRate);
            Assert.Equal(33f, baseline.roboticPoses.Single().value);
        }

        [Fact]
        public void DuplicateFamilyModules_FirstOneWins()
        {
            // Deployables / gear / lights collapse to one opinion per part per family,
            // matching the single DeployableGhostInfo / LightGhostInfo a part gets.
            ConfigNode partNode = PartWithModules(
                Module("ModuleDeployableSolarPanel", ("deployState", "EXTENDED")),
                Module("ModuleDeployableRadiator", ("deployState", "RETRACTED")));

            SnapshotPartBaseline baseline =
                GhostVisualBuilder.TryParseSnapshotPartBaseline(partNode);

            Assert.NotNull(baseline);
            Assert.True(baseline.deployableExtended);
        }

        #endregion
    }
}
