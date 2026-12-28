using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;

namespace Parsek
{
    /// <summary>A type of a mod and the members Parsek reads of it by name.</summary>
    internal sealed class SupportedModType
    {
        /// <summary>A part module by its cfg name, else a type by its full name.</summary>
        internal string name;
        internal bool isPartModule;
        /// <summary>Fields, properties and methods. "a|b": one of the two is enough. "a:Boolean": of that
        /// type, for a member Parsek uses as it is instead of as text.</summary>
        internal string[] members;
    }

    /// <summary>One mod <see cref="ModUpdateCheck"/> looks at.</summary>
    internal sealed class SupportedMod
    {
        internal string name;
        /// <summary>Its DLL's name and, where it declares another one, its KSPAssembly name.</summary>
        internal string[] assemblies;
        internal SupportedModType[] types;
    }

    /// <summary>
    /// What Parsek reads of each supported mod by name, for the check at startup
    /// (<see cref="ModUpdateCheck"/>). A module of <see cref="ModPartModuleTable"/> is only named here:
    /// its row says which members. The others list what the code that reads them names. Read from the
    /// versions of 2026-12 (docs/dev/mod-compatibility-notes.md, "The check at startup").
    /// </summary>
    internal static class SupportedMods
    {
        internal static readonly SupportedMod[] All =
        {
            // Nertea's mods. A DLL of theirs often comes with several of them.
            Mod("Station Parts Expansion Redux", "HabUtils",
                Module(ModPartModuleTable.HabitatModuleName), Module(ModPartModuleTable.CentrifugeModuleName),
                Module(ModPartModuleTable.AdjustableLegModuleName, "ExtenderTransformName", "BaseTransformName",
                    "ExtenderMin", "ExtenderMax", "LegExtension", "FootTransformName", "FeetPointOutwards")),
            Mod("Near Future Solar", "NearFutureSolar", Module(ModPartModuleTable.CurvedSolarPanelModuleName)),
            Mod("Near Future Electrical", "NearFutureElectrical", Module(ModPartModuleTable.MultiJettisonModuleName),
                Module("RadioactiveStorageContainer", "fuelModuleID", "SafeFuel", "wasteModuleID", "DangerousFuel")),
            Mod("Near Future Spacecraft", "NearFutureUtils", Module(ModPartModuleTable.AdvancedColorChangerModuleName)),
            Mod("Deployable Engines", "DeployableEngines", Module(ModPartModuleTable.DeployableEngineModuleName),
                Module(ModPartModuleTable.MultiStateEngineModuleName),
                Module(GhostVisualBuilder.AdvancedLookAtModuleName)),
            Mod("SystemHeat", "SystemHeat", Module(ModPartModuleTable.SystemHeatColorAnimatorModuleName),
                Module(ModPartModuleTable.SystemHeatRadiatorModuleName),
                Module("ModuleSystemHeatResourceAnimator", "ScalarModuleID", "ResourceName")),
            Mod("SpaceDust", "SpaceDust", Module("ModuleSpaceDustHarvester"), Module("ModuleSpaceDustScanner"),
                Module("ModuleSpaceDustTelescope")),
            Mod("Far Future Technologies", "FarFutureTechnologies",
                Module("FusionReactor", "currentModeIndex", "ChargeGoal", "CurrentCharge"),
                Module("ModuleFusionEngine", "currentModeIndex", "ChargeGoal", "CurrentCharge"),
                Module(PulseEnginePlan.ModuleName, "engineID", "PulseInterval", "PulseSpeed", "PulseDuration",
                    "PulseAnimation", "PulseVFXTransformName", "lightIntensityCurve", "emissiveColorAnimatorID",
                    "MovePulseVFX", "PulseVFXDistance"),
                Module(GhostVisualBuilder.ColorAnimatorModule, "moduleID", "animRate", "colorScale", "redCurve",
                    "greenCurve", "blueCurve", "alphaCurve", "shaderProperty", "includedTransformList"),
                Module(GhostVisualBuilder.AntimatterTankModule, "ContainmentCost", "ContainmentEnabled", "FuelName",
                    "OnLightAnimatorName", "OffLightAnimatorName")),
            Mod("ReStock", "Restock", Module(GhostVisualBuilder.ReStockConstraintsModuleName),
                Module(GhostVisualBuilder.ReStockRcsGlowModule, "shaderColorParameter"),
                Module(GhostVisualBuilder.ReStockEnhancedLightModule, "cookiePath")),
            Mod("Waterfall", WaterfallCompat.AssemblyName, Module(WaterfallCompat.WaterfallModuleName),
                Type(GhostVisualBuilder.WaterfallShaderLoaderType, GhostVisualBuilder.WaterfallGetShaderMethod)),

            // Part packs.
            Mod("DMagic Orbital Science", DMagicScienceCorrectionPatch.AssemblyName,
                Module("DMModuleScienceAnimate"), Module("DMXRayDiffract"), Module("DMUniversalStorageScience"),
                Module("DMBioDrill"), Module("DMReconScope"), Module("DMSolarCollector"),
                Module("DMUniversalStorageSolarCollector"), Module("DMRoverGooMat"), Module("DMSoilMoisture"),
                Module("DMUniversalStorageSoilMoisture"), Module("DMAnomalyScanner"),
                Module(ModPartModuleTable.SigintModuleName), Module(ModPartModuleTable.BathymetryModuleName),
                Module("DMAsteroidScanner"), Module("DMSeismicHammer"),
                Type(DMagicScienceCorrectionPatch.WatcherTypeName, DMagicScienceCorrectionPatch.HandlerMethod)),
            Mod("DMModuleScienceAnimateGeneric", "DMModuleScienceAnimateGeneric",
                Module("DMModuleScienceAnimateGeneric")),
            Mod("Kerbal Planetary Base Systems", "PlanetarySurfaceStructures",
                Module(ModPartModuleTable.PlanetaryModuleName), Module(ModPartModuleTable.PlanetaryLightModuleName),
                Module(GhostAttachedMeshes.ModuleName, "nodeNames", "transormNames", "replaceNodeNames",
                    "replaceTransformNames", "showAllWithNoAttachment"),
                Module(GhostAttachedMeshes.ModelSwitchModuleName, "transformNames", "numModel"),
                Module(GhostAttachedMeshes.MeshToggleModuleName, "transformNames", "transformsVisible")),
            Mod("Bluedog Design Bureau", "BDB", Module("ModuleBdbDecouplerAnimation"),
                Module("ModuleBdbMercuryLandingBag"), Module("ModuleBdbAnimatedEngine"), Module("ModuleBdbJettison"),
                Module("ModuleBdbScuppers"),
                Module(GhostMeshSwitches.BdbSymmetricalPart, "isSideA", "transformNameA", "transformNameB")),
            Mod("Simple Adjustable Fairings", "SimpleAdjustableFairings",
                Module(ModPartModuleTable.AdjustableFairingModuleName, "numSegments", "segmentLength")),
            Mod("Tundra Exploration", "TundraExploration", Module("ModuleTundraDecoupler"),
                Module("ModuleTundraAnchoredDecoupler"),
                Module(GhostMeshSwitches.TundraSoot, "selectedIndex", "toggleSoot", "ObjectNames")),
            Mod("Firespitter", "Firespitter", Module("FSwheel"), Module("FSanimateGeneric"),
                Module(ModPartModuleTable.FirespitterEngineModuleName, "maxRPM", "powerProduction", "engineBrake"),
                Module(ModPartModuleTable.FirespitterRotorModuleName), Module(ModPartModuleTable.FirespitterWingModuleName),
                Module(ModPartModuleTable.FirespitterAirBrakeModuleName), Module(ModPartModuleTable.FirespitterTiltModuleName),
                Module(ModPartModuleTable.FirespitterPropellerModuleName, "propellerName", "spinUpTime", "rotationSpeed",
                    "useRotorDiscSwap", "duplicatedBlades", "rotorDiscName", "rotorDiscFadeInStart", "rotorDiscSpeed"),
                Module(ModPartModuleTable.FirespitterTweakModuleName),
                Module(ModPartModuleTable.FirespitterSwivelModuleName, "allowInvert", "targetObject"),
                Module(GhostMeshSwitches.FsMeshSwitch, "selectedObject", "objects"),
                Module(GhostMeshSwitches.FsTextureSwitch, "selectedTexture"),
                Module(GhostMeshSwitches.FsTextureSwitch2, "selectedTexture", "objectNames", "textureNames", "mapNames",
                    "textureRootFolder")),
            Mod("Impact!", "Impact", Module("Spectrometer"), Module(ParsekFlightSplitBrancher.ShotModuleName)),
            Mod("USITools", "USITools", Module("ModuleAirbag"), Module("FloaterModule"), Module("LifeBoat"),
                Module("USIAnimation")),
            Mod("KSPWheel", "KSPWheel", Module(KspWheelModule.BaseModuleName, KspWheelModule.ScaleField, "springRating"),
                Module(KspWheelModule.DeploymentModuleName, "animationName", "animationSpeed", "invertAnimation"),
                Module(KspWheelModule.GearModuleName, "animationSpeed", "maxSteeringAngle", "strutRotation",
                    "wheelRotation", "strutExtension", "isFlipped"),
                Module(KspWheelModule.SidedModelModuleName, "symmetryModel", ProceduralPartShape.MirroredKey),
                Module(KspWheelSpec.RotationModuleName, "wheelMeshName", "rotationAxis"),
                Module(KspWheelSpec.SteeringModuleName, "steeringName", "steeringAxis", "maxSteeringAngle",
                    "steeringLimit", "steeringLocked"),
                Module(KspWheelSpec.SuspensionModuleName, "suspensionName", "suspensionAxis", "suspensionOffset"),
                Module(KspWheelSpec.SliderModuleName, "ControlValue"),
                Module(KspWheelSpec.TracksModuleName, "smrIndex", "trackLength", "trackDir", "invertTrackTexture")),
            Mod("Planetside Exploration Technologies", "PlanetsideExplorationTechnologies",
                Module(ModPartModuleTable.WindTurbineModuleName, "rotationPivotName", "savedRotation")),
            Mod("Universal Storage 2", new[] { "UniversalStorage2", "Universal Storage 2" },
                Module("USAnimateGeneric"), Module("USSimpleScience"),
                Module(GhostMeshSwitches.UsAdvancedScience, "greebleTransform", "greeblesActive"), Module("USDecouple"),
                Module(GhostMeshSwitches.UsMeshSwitch, "MeshTransforms", "SwitchID", "CurrentSelection"),
                Module(GhostMeshSwitches.UsSolarSwitch, "solarMeshTransformName", "SolarPanelsLocked", "IsActive"),
                Module(GhostMeshSwitches.UsGreeble, "GreebleTransform", "IsActive", "CheckBottomNode", "BottomNodeName")),
            Mod("Near Future Aeronautics", "KerbalActuators", Module(ModPartModuleTable.PropSpinnerModuleName,
                "mirrorRotation", "reverseThrust", "standardBladesName", "blurredRotorName", "rotorRotationAxis",
                "rotorTransformName", "rotorRPM", "blurredRotorRPM")),
            Mod("Interstellar Fuel Switch", "InterstellarFuelSwitch",
                Module(ModPartModuleTable.FillClipModuleNames[0], "animationName", "animationExponent", "maximumRatio",
                    "resourceName"),
                Module(ModPartModuleTable.FillClipModuleNames[1], "animationName"),
                Module(GhostMeshSwitches.IfsMeshSwitch, "selectedObject", "objects"),
                Module(GhostMeshSwitches.IfsTextureSwitch, "selectedTexture"),
                Module(GhostMeshSwitches.IfsTextureSwitch2, "selectedTexture", "objectNames", "textureNames")),
            Mod("HabTech2", "HabTech2", Module(GhostMeshSwitches.HabTechUpgrades),
                Module(GhostMeshSwitches.HabTechItem, "upgradeName")),
            Mod("B9 Part Switch", "B9PartSwitch",
                // The saved key "currentSubtype" is this property's.
                Module(GhostB9Subtypes.ModuleName, "CurrentSubtypeName", GhostB9Subtypes.ModuleIdKey),
                Module(GhostB9Subtypes.DisableModuleName)),
            Mod("B9 Animation Modules", "B9AnimationModules",
                Module(GhostB9ClipDrive.ThrottleModuleName, "animationName", "responseSpeed", "layer", "engineID"),
                Module(GhostB9ClipDrive.EngineMultiModeModuleName, "animationName", "responseSpeed", "layer",
                    "throttleCurvePrimary", "throttleCurveSecondary", "machCurvePrimary", "machCurveSecondary",
                    "shutdownState", "idleState", "idleThreshold"),
                Module(GhostB9ClipDrive.IntakeModuleName, "animationName", "responseSpeed", "layer", "machCurve",
                    "intakeClosedState")),
            Mod("TweakScale", "Scale", Module(GhostPartScaleFields.ModuleName,
                // Rescaled saves the factor, the original mod the size and the default size.
                GhostPartScaleFields.FactorKey + "|" + GhostPartScaleFields.SizeKey,
                GhostPartScaleFields.FactorKey + "|" + GhostPartScaleFields.DefaultSizeKey)),
            Mod("IndicatorLights", "IndicatorLights",
                Module(IndicatorLampColors.EmissiveModule, "target", "renderType", "emissiveName"),
                Module("ModuleToggleLED"), Module("ModuleResourceLevelIndicator"),
                Module("ModuleResourceEnabledIndicator"), Module("ModuleReactionWheelIndicator"),
                Module("ModuleDockingCrossfeedIndicator"), Module("ModuleDockingStateIndicator"),
                Module("ModuleScienceDataIndicator"), Module("ModuleScienceContainerIndicator"),
                Module("ModuleCrewIndicator")),
            Mod("Infernal Robotics Next", "InfernalRoboticsNext",
                Module(InfernalRoboticsServo.ServoModuleName, InfernalRoboticsServo.SwapKey,
                    InfernalRoboticsServo.CommandedPositionKey, InfernalRoboticsServo.Correction0Key,
                    InfernalRoboticsServo.Correction1Key, InfernalRoboticsServo.IsRotationalField,
                    InfernalRoboticsServo.AxisField, InfernalRoboticsServo.FixedMeshField,
                    InfernalRoboticsServo.MovingMeshField, InfernalRoboticsServo.ModeField),
                Module(InfernalRoboticsServo.SizeModuleName, InfernalRoboticsServo.SizeFactorKey)),
            Mod("IR Connection System", new[] { "IRConnectionSystem", "IR-ConnectionSystem" },
                Module(DockingPortModules.LatchingEndModuleName, "vesselInfo:DockedVesselInfo",
                    "dockedPartUId:UInt32", "DockStatus"),
                Module(DockingPortModules.GrappleFixtureModuleName, "vesselInfo:DockedVesselInfo",
                    "dockedPartUId:UInt32", "DockStatus"),
                Module(DockingPortModules.BerthingModuleName, "vesselInfo:DockedVesselInfo",
                    "dockedPartUId:UInt32", "DockStatus")),
            Mod("Docking Functions", "DockingFunctions",
                Type(DockingHelperUndockPatch.HelperTypeName, DockingHelperUndockPatch.MethodName)),
            Mod("Procedural Parts", "ProceduralParts",
                Module(ProceduralPartShape.PartModuleName, ProceduralPartShape.ShapeNameKey, "shape", "InitializeObjects",
                    "InitializeShapes", "UpdateTexture"),
                Module(ProceduralPartShape.BoosterModuleName, "selectedBell", "bellTransform",
                    "thrustVectorTransformName"),
                Module(ProceduralPartShape.HeatShieldModuleName)),
            Mod("Decoupler Shroud", "DecouplerShroud",
                Module(ProceduralPartShape.ShroudModuleName, "shroudEnabled", "invisibleShroud", "segments",
                    "getTextureNames", "generateShroud", "shroudShaper", "changeMaterial", "shroudMats"),
                Module(ProceduralPartShape.DecouplerSizeModuleName, "diameter", "setScale")),
            Mod("Procedural Fairings", "ProceduralFairings",
                Module(ProceduralPartShape.FairingBaseModuleName, "UpdatePartProperties"),
                Module(ProceduralPartShape.FairingSideModuleName, "rebuildMesh", "maxRad", "inlineHeight", "cylEnd",
                    "noseHeightRatio")),
            Mod("B9 Procedural Wings", new[] { "B9-PWings-Fork", "B9 Aerospace Procedural Wings" },
                Module(ProceduralPartShape.WingModuleName, "sharedBaseLength", "sharedBaseWidthRoot",
                    "sharedBaseWidthTip", "sharedBaseOffsetTip", "SetupMeshFilters", "SetupMeshReferences",
                    "UpdateMaterials", "UpdateGeometry")),
            Mod("Conformal Decals", "ConformalDecals",
                Module(GhostDecalPlan.DecalModuleName, GhostDecalPlan.MaterialsField, GhostDecalPlan.ModelField,
                    GhostDecalPlan.ProjectorField, GhostDecalPlan.DepthField, GhostDecalPlan.BaseNormalField,
                    GhostDecalPlan.UpdateMaterialsMethod),
                Module(GhostDecalPlan.FlagModuleName, GhostDecalPlan.FlagUrlField, GhostDecalPlan.CustomFlagField,
                    GhostDecalPlan.UpdateFlagMethod),
                Module(GhostDecalPlan.TextModuleName, GhostDecalPlan.UpdateTextMethod),
                Type(GhostDecalPlan.ConfigTypeName, GhostDecalPlan.BlacklistMethod)),
            Mod("RealChute", "RealChute",
                Module(ParachuteProtoModuleRead.RealChuteModuleName, RealChuteLiveRead.CanopyListFieldName),
                Module(RealChuteGhostSpecReader.ProceduralChuteModuleName, "caseId"),
                Type("RealChute.Parachute", RealChuteLiveRead.CanopyStateFieldName,
                    RealChuteLiveRead.CanopyDeployAltFieldName, RealChuteLiveRead.CanopyPreDeployedDiameterFieldName,
                    RealChuteLiveRead.CanopyDeployedDiameterFieldName)),
            Mod("Ferram Aerospace Research", "FerramAerospaceResearch",
                Module(FerramChuteRead.ModuleName, FerramChuteRead.StatePropertyName,
                    FerramChuteRead.DeployAltitudeName, FerramChuteRead.PreDeployedDiameterName,
                    FerramChuteRead.DeployedDiameterName, FerramChuteRead.SemiDeploymentSpeedName,
                    FerramChuteRead.DeploymentSpeedName, FerramChuteRead.CurrentAreaName,
                    FerramChuteRead.InvertCanopyName, FerramChuteRead.CanopyNameName,
                    FerramChuteRead.CapNameName, FerramChuteRead.SemiDeployedAnimationName,
                    FerramChuteRead.FullyDeployedAnimationName),
                Module(ModPartModuleTable.FerramSurfaceModuleName, "CalculateSurfaceFunctions",
                    "AoAOffsetFromFlapDeflection"),
                Module(GhostVisualBuilder.FerramGeometryModuleName)),

            // Mods Parsek binds to outside the parts.
            Mod("SCANsat", ScanSatProgressAdapter.AssemblyName, Module(ModPartModuleTable.ScanSatModuleName),
                Type("SCANsat.SCANcontroller", "controller", "loaded:Boolean", "GetAllData", "addToBodyData"),
                Type("SCANsat.SCAN_Data.SCANdata", "Coverage:Int16[,]", "Body", "updateCoverage"),
                Type("SCANsat.SCANUtil", "registerSensorExternal")),
            Mod("ResearchBodies", ResearchBodiesLive.AssemblyName,
                Type("ResearchBodies.ResearchBodies", "APIReady", "Instance", "Enabled"),
                Type("ResearchBodies.Database", "instance", "CelestialBodies"),
                Type("ResearchBodies.CelestialBodyInfo", "isResearched:Boolean", "researchState:Int32", "ignore:Boolean"),
                Type(ResearchBodiesCompat.ControllerTypeName, "instance", "SetIndividualBodyDiscoveryLevel",
                    "setCBContractWeight", "onMapEntered", ResearchBodiesCompat.ProcessVesselMethod,
                    ResearchBodiesCompat.StopPlanMethod, "Research", "LaunchResearchPlan", "FoundBody")),
            Mod("DeepFreeze", DeepFreezeBook.AssemblyName,
                Type(DeepFreezeBook.ScenarioTypeName, "Instance", "APIReady:Boolean", "DFgameSettings"),
                Type("DF.KerbalInfo", "Save", "Load"), Type("DF.PartInfo", "Save", "Load"),
                Type("DF.VesselInfo", "Save", "Load")),
            Mod("USI Life Support", FrozenCrewReader.CryoTankDll,
                Module(FrozenCrewSnapshot.CryoTankModule, "KerbalName", "FreezerEngaged")),
            Mod(KerbinInstituteCompat.ModName, KerbinInstituteCompat.AssemblyName,
                Type(KerbinInstituteCompat.TypeName, KerbinInstituteCompat.GainMethod,
                    KerbinInstituteCompat.GainCompletedMethod)),
            Mod(KerbalKonstructsCompat.ModName, KerbalKonstructsCompat.AssemblyName,
                Type(KerbalKonstructsCompat.MainTypeName, KerbalKonstructsCompat.RecoveryMethod),
                Type(KerbalKonstructsCompat.SiteManagerTypeName, KerbalKonstructsCompat.OpenSiteMethod,
                    KerbalKonstructsCompat.CloseSiteMethod),
                Type(KerbalKonstructsCompat.SiteTypeName, KerbalKonstructsCompat.SiteNameField),
                Type(KerbalKonstructsCompat.BaseWindowTypeName, KerbalKonstructsCompat.BaseWindowMethod),
                Type(KerbalKonstructsCompat.FlightWindowTypeName, KerbalKonstructsCompat.FlightWindowMethod),
                Type(KerbalKonstructsCompat.KscWindowTypeName, KerbalKonstructsCompat.RepairAllMethod),
                Type(KerbalKonstructsCompat.DatabaseTypeName, "instancedByUUID"),
                Type(KerbalKonstructsCompat.InstanceTypeName, "launchSite", "model"),
                Type(KerbalKonstructsCompat.ModelTypeName, "title")),
            Mod("Contract Configurator", ContractConfiguratorCompat.AssemblyName,
                Type(ContractConfiguratorCompat.ContractConfiguratorTypeName, "CanAccept"),
                Type(ContractConfiguratorCompat.MissionControlUiTypeName, "SetContractTitle", "OnClickAvailable",
                    "OnClickAll", "displayModeAll:Boolean"),
                Type(ContractPackLive.ContractTypeTypeName, "name", "group", "maxSimultaneous:Int32", "maxCompletions:Int32",
                    "uniquenessChecks", "deadline:Single", "GetContractType", ContractPackOfferPatch.LimitsMethod,
                    ContractPackOfferPatch.UniqueValuesMethod),
                Type(ContractPackLive.ConfiguredContractTypeName, "contractType", "subType", "uniqueData"),
                Type(ContractPackLive.PreLoaderTypeName, "Instance", "contracts"),
                Type(ContractPackLive.GroupTypeName, "name", "parent", "maxSimultaneous:Int32", "maxCompletions:Int32"),
                Type(ContractPackLive.DataStoreTypeName, "StoreToConfigNode")),
            Mod("Station Science", "MOARStationScience",
                Type(ContractGoalKeyReader.StationExperimentTypeName, ContractGoalKeyReader.StationExperimentPartMethod,
                    ContractGoalKeyReader.StationExperimentBodyMethod)),
            Mod("ReStrategia", "ReStrategia", StrategiaEffects("ReStrategia")),
            Mod("Strategia", "Strategia", StrategiaEffects("Strategia")),
            Mod("HullcamVDS", new[] { HullcamBridge.AssemblyName, "HullcamVDS" },
                Type(HullcamBridge.CameraTypeName, "sCurrentCamera", "RestoreMainCamera", "CycleCamera", "Activate",
                    "UpdateCamera", "cameraName", "cameraTransformName", "cameraPosition", "cameraForward", "cameraUp",
                    "cameraFoVMin", "cameraFoVMax", "cameraZoomMult", "cameraClip", "cameraMode"),
                Type(HullcamBridge.FilterTypeName, "SetMode"), Type(HullcamBridge.ScreenTypeName, "HasTargetData")),
            Mod("Camera Tools", "CameraTools",
                Type(CameraToolsBridge.TypeName, "fetch", "cameraToolActive:Boolean", "toolMode", "cameraParent:GameObject",
                    "lastVesselCoM:Vector3", "camTarget:Part", "vesselRadius:Single", "presetOffset:Vector3",
                    "maintainInitialVelocity:Boolean", "useOrbital:Boolean", "initialVelocity:Vector3d",
                    "initialOrbit:Orbit", "randomMode:Boolean", "autoLandingCamEnabled:Boolean", "maxRelV:Single",
                    "wasActiveBeforeModeChange:Boolean", "activateWhenInFlightMode:Boolean",
                    "revertWhenInFlightMode:Boolean", "dogfightRotationTarget:Vector3", "currentPath",
                    CameraToolsBridge.ActivateMethod, CameraToolsBridge.RevertMethod, CameraToolsBridge.ChaseStepMethod,
                    CameraToolsBridge.NewKeyMethod, CameraToolsBridge.ViewKeyMethod)),
            Mod("Trajectories", "Trajectories",
                Type(TrajectoriesWatchOff.StepTypeName, TrajectoriesWatchOff.StepMethodName),
                Type("Trajectories.Settings", "DisplayTrajectories:Boolean", "DisplayTrajectoriesInFlight:Boolean",
                    "MainGUIEnabled:Boolean"),
                Type("Trajectories.MapOverlay", "Update"), Type("Trajectories.FlightOverlay", "Update"),
                Type("Trajectories.MainGUI", "Hide"), Type("Trajectories.NavBallOverlay", "SetDisplayEnabled"),
                Type("Trajectories.AppLauncherButton", "toolbarControl")),
            Mod("Kerbal Engineer", "KerbalEngineer",
                Type(KerbalEngineerSwitch.CoreTypeName, KerbalEngineerSwitch.UpdateMethodName,
                    "switchVesselOnUpdate:Boolean", "switchVesselTarget:Vessel", "switchVesselTargetTarget:ITargetable",
                    "FixedUpdate", "IsDisplayable", "IsKerbalLimited"),
                Type(KerbalEngineerWatch.SectionTypeName, "Draw"), Type(KerbalEngineerWatch.ReadoutTypeName, "DrawLine"),
                Type(KerbalEngineerWatch.RendezvousTypeName, "Update", "TrackingStationSource:ITargetable")),
            Mod("Easy Vessel Switch", "EasyVesselSwitch",
                Type(EasyVesselSwitch.ControllerTypeName, EasyVesselSwitch.SwitchClickMethod,
                    EasyVesselSwitch.FocusClickMethod)),
            Mod("Firefly", GhostAeroFx.StockAeroFxReplacementAssemblies,
                Type("Firefly.AssetLoader", "Instance", "allAssetsLoaded:Boolean", "globalMaterial:Material",
                    "loadedPrefabs", "loadedTextures"),
                Type("Firefly.ConfigManager", "Instance", "TryGetBodyConfig", "partConfigs", "particleConfigs"),
                Type("Firefly.ModSettings", "I", "fields"),
                Type("Firefly.GUI.WindowManager", "Instance", "fireflyWindow")),
            Mod(BackgroundResourceBridge.ModName, BackgroundResourceBridge.AssemblyName,
                Type(BackgroundResourceBridge.ModuleTypeName, BackgroundResourceBridge.ProcessorField,
                    BackgroundResourceBridge.MarkDirtyMethod, BackgroundResourceBridge.DirtyUpdateMethod,
                    BackgroundResourceBridge.CompleteWorkMethod, BackgroundResourceBridge.RecordStateMethod),
                Type(BackgroundResourceBridge.ProcessorTypeName, BackgroundResourceBridge.LastUpdateField + ":Double",
                    BackgroundResourceBridge.NextChangepointField + ":Double",
                    BackgroundResourceBridge.UpdateStateMethod, BackgroundResourceBridge.LinkSnapshotsMethod,
                    BackgroundResourceBridge.InventoriesField, BackgroundResourceBridge.LinkNeededField + ":Boolean"),
                Type(BackgroundResourceBridge.InventoryTypeName, BackgroundResourceBridge.FlightIdField + ":UInt32",
                    BackgroundResourceBridge.ModuleIdField, BackgroundResourceBridge.ResourceNameProperty,
                    BackgroundResourceBridge.AmountField + ":Double", BackgroundResourceBridge.OriginalAmountField + ":Double",
                    BackgroundResourceBridge.SnapshotProperty)),
            // Only their presence is read.
            Mod("Persistent Rotation", FlightRecorder.PersistentRotationAssemblyNames),
            Mod("Parallax", FarWatchTerrainReset.ParallaxAssemblies),
            Mod("StageRecovery", StageRecoveryCompat.AssemblyName),
        };

        /// <summary>The Strategia effects that pay directly, in the original's or the fork's
        /// namespace (<see cref="StrategiaCompat"/>).</summary>
        private static SupportedModType[] StrategiaEffects(string space)
        {
            return StrategiaCompat.SubjectMethods.Concat(StrategiaCompat.ScienceMethods).Concat(StrategiaCompat.PlainMethods)
                .GroupBy(m => m.Key, m => m.Value)
                .Select(g => Type(space + "." + g.Key,
                    (g.Key == StrategiaCompat.ExplorationType ? g.Concat(new[] { "explorationType" }) : g).ToArray()))
                .ToArray();
        }

        private static SupportedMod Mod(string name, string assembly, params SupportedModType[] types)
            => Mod(name, new[] { assembly }, types);

        private static SupportedMod Mod(string name, string[] assemblies, params SupportedModType[] types)
            => new SupportedMod { name = name, assemblies = assemblies, types = types };

        private static SupportedModType Module(string name, params string[] members)
            => new SupportedModType { name = name, isPartModule = true, members = members };

        private static SupportedModType Type(string name, params string[] members)
            => new SupportedModType { name = name, members = members };
    }
}
