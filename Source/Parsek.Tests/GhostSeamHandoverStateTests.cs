using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a seam hand-over (todo SEAM-GHOST-HANDOVER) does with every field of the ghost state
    /// and of the per-part infos it holds: one row a field. A field added later without a row turns
    /// <see cref="EveryStateField_HasADecision"/> or <see cref="EveryPartInfoField_HasADecision"/>
    /// red, because a field nobody decided on is how a handed-over ghost keeps something of the
    /// piece before. The Unity half of the same rows is the in-game category GhostSeamHandover.
    /// </summary>
    [Collection("Sequential")]
    public class GhostSeamHandoverStateTests : IDisposable
    {
        internal enum Decision
        {
            // The object, a reference bound to it, or a flag that says what is already applied to it.
            Carry,
            // The successor's state keeps the default a new state has.
            Reset,
            // Set again from the successor's own recording by the spawn, the reset or the engine.
            Derive,
        }

        private static readonly Dictionary<string, Decision> StateFields = new Dictionary<string, Decision>
        {
            { "vesselName", Decision.Derive },
            { "recordingId", Decision.Derive },
            { "ghost", Decision.Carry },
            { "playbackIndex", Decision.Reset },
            { "kscPlaybackFrameSourceKey", Decision.Reset },
            { "partEventIndex", Decision.Reset },
            { "partsChangeEvents", Decision.Reset },
            { "partsChangeFromIndex", Decision.Reset },
            { "partsChangeUT", Decision.Reset },
            { "loopPartMaskCursor", Decision.Reset },
            { "loopPartMaskGeneration", Decision.Reset },
            { "loopPartMaskHiddenPids", Decision.Reset },
            { "loopCycleIndex", Decision.Reset },
            { "fallClockOffsetUT", Decision.Reset },
            { "recordedEndCopy", Decision.Reset },
            { "endedCopyHeld", Decision.Reset },
            { "endedCopyWaitFrames", Decision.Reset },
            { "endedCopyHiddenMesh", Decision.Reset },
            { "meshSpawnTraced", Decision.Reset },
            { "isBoundaryOverlapSecondary", Decision.Reset },
            { "bodyFixedShiftSeconds", Decision.Reset },
            { "launchCut", Decision.Reset },
            { "loopTurnBackBodies", Decision.Reset },
            { "loopTurnBackLiveUT", Decision.Reset },
            { "loopReplayOffsetSeconds", Decision.Reset },
            { "landingTurnRiderBody", Decision.Reset },
            { "landingTurnRiderLiveUT", Decision.Reset },
            { "turnedConicBodies", Decision.Reset },
            { "startStationPhase", Decision.Reset },
            { "stationSpot", Decision.Reset },
            { "coastLeadSeconds", Decision.Reset },
            { "dockedHold", Decision.Reset },
            { "circling", Decision.Reset },
            { "shadowSections", Decision.Reset },
            { "partTree", Decision.Derive },
            { "snapshotPartTree", Decision.Reset },
            { "decoupleSnapshot", Decision.Derive },
            { "decoupleSnapshotRootPid", Decision.Derive },
            { "decoupleTopology", Decision.Derive },
            { "lastDecoupleBurstPid", Decision.Reset },
            { "lastDecoupleBurstUT", Decision.Reset },
            { "lastDecoupleBurstFrame", Decision.Reset },
            { "logicalPartIds", Decision.Derive },
            { "parachuteInfos", Decision.Carry },
            { "parachuteGrowthFloorUT", Decision.Reset },
            { "parachuteEventsApplied", Decision.Reset },
            { "jettisonInfos", Decision.Carry },
            { "engineInfos", Decision.Carry },
            { "rcsInfos", Decision.Carry },
            { "audioInfos", Decision.Carry },
            { "audioMuted", Decision.Carry },
            { "audioPaused", Decision.Derive },
            { "atmosphereFactor", Decision.Carry },
            { "cachedAudioBody", Decision.Carry },
            { "cachedAudioBodyName", Decision.Carry },
            { "roboticInfos", Decision.Carry },
            // The arm's objects are still shifted: the reset moves them back and drops the list, and
            // the next piece's walk applies every switch again (each one is carried into it).
            { "dockedArms", Decision.Carry },
            { "deployableInfos", Decision.Carry },
            { "wheelDamageInfos", Decision.Carry },
            { "activeDeployableTransitions", Decision.Carry },
            { "endMarkedDeploySchedule", Decision.Reset },
            { "endMarkedDeployScheduleSource", Decision.Reset },
            { "endMarkedDeployScheduleCount", Decision.Reset },
            { "endMarkedHorizonSource", Decision.Reset },
            { "endMarkedHorizonSeconds", Decision.Reset },
            { "roboticNextEventIndex", Decision.Reset },
            { "roboticNextEventIndexSource", Decision.Reset },
            { "roboticNextEventIndexCount", Decision.Reset },
            { "roboticSegmentsArmed", Decision.Reset },
            { "synthesizedMotionInfos", Decision.Carry },
            { "repaints", Decision.Carry },
            { "prevSynthRotation", Decision.Reset },
            { "prevSynthUT", Decision.Reset },
            { "smoothedAngularVelocity", Decision.Reset },
            { "prevGroundHeading", Decision.Reset },
            { "prevGroundHeadingUT", Decision.Reset },
            { "smoothedHeadingRateDegPerSec", Decision.Reset },
            { "launchDustInfo", Decision.Carry },
            { "launchDustLogSignature", Decision.Reset },
            { "launchDustLogKind", Decision.Reset },
            { "splashInfo", Decision.Reset },
            { "splashWaterDeathPids", Decision.Reset },
            { "evaJetpackDeployed", Decision.Reset },
            { "evaJetpackThrusting", Decision.Reset },
            { "evaRagdoll", Decision.Reset },
            { "evaJetpackPlumeInfo", Decision.Carry },
            { "evaJetpackPlumeUnavailable", Decision.Carry },
            { "evaJetpackPuffBurstWalkUT", Decision.Reset },
            { "stoppedFxFadeUT", Decision.Reset },
            { "heatInfos", Decision.Carry },
            { "nozzleGlows", Decision.Derive },
            { "nozzlePoses", Decision.Derive },
            { "nozzleGlowStartUT", Decision.Derive },
            { "lightInfos", Decision.Carry },
            { "lightPlaybackStates", Decision.Derive },
            { "waterfallAirLightFxCount", Decision.Carry },
            { "waterfallPlumes", Decision.Carry },
            { "contrails", Decision.Carry },
            { "colorChangerInfos", Decision.Carry },
            { "fairingInfos", Decision.Carry },
            { "snapshotBaselines", Decision.Carry },
            { "compoundPartInfos", Decision.Carry },
            { "fakeCanopies", Decision.Carry },
            { "reentryFxInfo", Decision.Carry },
            { "reentryFxPendingBuild", Decision.Derive },
            { "reentryMpb", Decision.Carry },
            { "explosionFired", Decision.Reset },
            { "breakupSeam", Decision.Reset },
            { "pauseHidden", Decision.Reset },
            { "rcsSuppressed", Decision.Carry },
            { "visualFxSuppressed", Decision.Carry },
            { "fidelityReduced", Decision.Reset },
            { "distanceLodReduced", Decision.Carry },
            { "fidelityDisabledRenderers", Decision.Carry },
            { "simplified", Decision.Reset },
            { "warpZoneExemptLastRealtime", Decision.Reset },
            { "deferVisibilityUntilPlaybackSync", Decision.Derive },
            { "anchorRetiredThisFrame", Decision.Derive },
            { "positionedFrame", Decision.Reset },
            { "positionedThisFrame", Decision.Derive },
            { "cameraPivot", Decision.Carry },
            { "cameraPivotCentre", Decision.Derive },
            { "hullCentre", Decision.Derive },
            { "horizonProxy", Decision.Carry },
            { "seamGhostTakenBy", Decision.Reset },
            { "pendingVisualBuild", Decision.Reset },
            { "pendingSpawnLifecycle", Decision.Derive },
            { "pendingSpawnFlags", Decision.Derive },
            { "lastInterpolatedVelocity", Decision.Reset },
            { "lastInterpolatedSurfaceVelocity", Decision.Reset },
            { "lastInterpolatedSurfaceVelocitySource", Decision.Reset },
            { "lastInterpolatedStockSurfaceSpeed", Decision.Reset },
            { "lastInterpolatedStockSpeedChord", Decision.Reset },
            { "lastInterpolatedBodyName", Decision.Reset },
            { "lastInterpolatedAltitude", Decision.Reset },
            { "smokeDensityBodyName", Decision.Carry },
            { "smokeDensityAltitude", Decision.Carry },
            { "smokeDensity", Decision.Carry },
            { "engineAir", Decision.Carry },
            { "engineAirSerial", Decision.Carry },
            { "wheelGroundContact", Decision.Reset },
            { "lastValidHorizonForward", Decision.Carry },
            { "currentZone", Decision.Reset },
            { "hiddenByZone", Decision.Reset },
            { "lastDistance", Decision.Reset },
            { "lastRenderDistance", Decision.Reset },
            { "flagEventIndex", Decision.Reset },
            { "heldPartSamples", Decision.Reset },
            { "heldPartSamplesSource", Decision.Reset },
            { "heldPartSamplesSourceCount", Decision.Reset },
            { "heldPartVisual", Decision.Carry },
            { "heldPartVisualPart", Decision.Reset },
            { "heldPartVisualVariant", Decision.Reset },
            { "heldPartBuildFailed", Decision.Reset },
            { "heldPartShownSampleUT", Decision.Reset },
            // Set by the successor's first drawn frame; its cable events are read from its own recording.
            { "drawnUT", Decision.Reset },
            { "cableSamples", Decision.Reset },
            { "cableSamplesSource", Decision.Reset },
            { "cableSamplesSourceCount", Decision.Reset },
            // Found again on the next frame: the rigs are components of the ghost that moves.
            { "ghostKerbals", Decision.Reset },
            { "kerbalAlone", Decision.Reset },
            // The same: its curves run over the whole row, so the next piece reads on from them.
            { "marks", Decision.Reset },
            { "hadVisibleRenderersLastFrame", Decision.Reset },
            // Found by the walk of the next piece's first drawn frame.
            { "shownRenderer", Decision.Reset },
            { "appearanceCount", Decision.Reset },
            { "initialRelativeActivationHiddenPrimed", Decision.Reset },
            { "initialRelativeActivationHiddenFramesRemaining", Decision.Reset },
            { "spawnedAtChainSeam", Decision.Derive },
            { "spawnedAtSeatDismount", Decision.Derive },
            { "heldDismountKerbalPartPid", Decision.Derive },
            { "heldDismountEvaRecordingId", Decision.Derive },
        };

        // Built = never written after the build; Reset = back at its default after
        // ResetHandedOverNumbers; Restored = back at its built value (cells below); Restart = the
        // nozzle or engine edge re-bind starts it again; Carry = describes what is applied to the object; Written =
        // remembers the last write to the object or the air it was sized in, and the in-game cells
        // compare the object; BehindFlag = read only behind a flag that is reset, and compared there
        // only while the flag is on; LogOnce = only words, a log line's timing or an answer kept; Redriven = what was
        // last written for the lamp's level and the air, which the new piece's first frame writes
        // again (Waterfall installs only, which no seam lane flies); InGame = reset by a
        // Unity write, pinned by the in-game equality cells, which also compare every Built field.
        private static readonly Dictionary<Type, string> PartInfoFields = new Dictionary<Type, string>
        {
            { typeof(EngineGhostInfo), "currentPower:Reset edge:Restart startEdge:Restart pulsed:Built thrustFraction:BehindFlag thrustAirSerial:Written thrustThrottle:BehindFlag partPersistentId:Built moduleIndex:Built partName:Built effectNames:Built fxSource:Built effectsNodeSystemCount:Built supplementSystemCount:Built legacySystemCount:Built particleSystems:Built kspEmitters:Built particleBaselines:Built emissionCurve:Built speedCurve:Built fxRules:Built engine:Built usesThrustFraction:Built usesAirFx:Built fxAir:Written fxAirSerial:Written smokeTrailFades:Built surfaceFx:Built" },
            { typeof(GhostSmokeTrailFade), "appliedLevel:Reset renderer:Built maxAlpha:Built fadeStartDns:Built fadeEndDns:Built shaderColorName:Built fadedColor:Built fadeToColor:Built material:Written" },
            { typeof(RcsGhostInfo), "currentPower:Reset nozzleMask:Reset recordedNozzles:Built partPersistentId:Built moduleIndex:Built particleSystems:Built kspEmitters:Built particleBaselines:Built emissionCurve:Built speedCurve:Built emissionScale:Built speedScale:Built fxRules:Built activeNozzles:Built maskUsable:Built mappedNozzleMask:Built kspEmitterNozzles:Built fxRuleNozzles:Built particleThrusters:Built plainPower:Built" },
            { typeof(AudioGhostInfo), "currentPower:Reset partPersistentId:Built moduleIndex:Built selectionOrder:Built priorityClass:Built audioSource:Built clip:Built volumeCurve:Built pitchCurve:Built" },
            { typeof(RoboticGhostInfo), "currentValue:Restored builtValue:Built active:Reset lastUpdateUT:Reset hasSegment:Reset spinRpm:Reset spinFromUT:Reset spinFromAngle:Reset steeringAngleDegrees:Reset segStartUT:BehindFlag segStartValue:BehindFlag segEndUT:BehindFlag segEndValue:BehindFlag followerReposeLogged:LogOnce rotorSpinLogged:LogOnce interpolationLogged:LogOnce partPersistentId:Built moduleIndex:Built moduleName:Built servoTransform:Built axisLocal:Built stowedPos:Built stowedRot:Built visualMode:Built poseAngleOffsetDegrees:Built spawnValue:Built hasSnapshotBaseline:Built wheelRadius:Built servoAttachConfig:Built hasSnapshotGeometryPose:Built snapshotGeometryPos:Built snapshotGeometryRot:Built followers:Built transformConstraints:Built nestedServos:Built pistonSlaves:Built pistonBaseLocalPos:Built infernalJoint:Built turnPivot:Built movingPartPid:Built hitch:Built hitchLead:Built konstructionServo:Built" },
            { typeof(KonstructionServoGhostInfo), "moved:Built ways:Built" },
            { typeof(KonstructionServoTransform), "t:Built restPos:Built restRot:Built parentScale:Built ways:Built" },
            { typeof(KonstructionServoWay), "turns:Built perUnit:Built value:InGame" },
            { typeof(HitchGhostInfo), "bend:InGame part:Built parentEnd:Built ends:Built rings:Built ringShares:Built otherEnd:Built" },
            { typeof(GhostDockedArms), "released:InGame links:InGame pieces:InGame placed:InGame" },
            { typeof(GhostDockedPiece), "partPids:InGame onPiece:InGame partPid:InGame onPid:InGame relPos:InGame relRot:InGame movePos:InGame moveRot:InGame part:InGame on:InGame members:InGame jointPos:InGame jointRot:InGame" },
            { typeof(DeployableGhostInfo), "transitionActive:Reset transitionDurationSeconds:Reset transitionEventUT:Reset transitionStartUT:BehindFlag transitionStartFraction:BehindFlag transitionTargetFraction:BehindFlag clipLengthSeconds:Restored surfaceClipAngleDeg:Restored builtSurfaceDeployedRots:Reset builtSurfaceClipLengthSeconds:BehindFlag builtSurfaceClipAngleDeg:BehindFlag deployFraction:InGame currentDeployed:InGame breakSubtreeHidden:InGame partPersistentId:Built transforms:Restored lookAtConstraints:Built colors:Restored poseClip:Built poseClipStop:Built breakSubtreeRoot:Built extendMotionSeconds:Restored retractMotionSeconds:Restored surfaceComposition:Built snapsOnEvent:Built engineClip:Built engineClipModuleIndex:Built engineRunMask:Reset stowedObjects:Built stowedObjectsHidden:InGame spawnStowedObjectsHidden:Built clips:Built sharedPoses:Built moduleIndex:Built clipLayer:Built cargoBay:Built poseReleasedUT:Reset sharedTransforms:Built secondClip:Built firstClipSpan:Built secondClipSpan:Built startSeedSnaps:Built retractClipSeconds:Built startPoses:Built atStartPose:InGame notHeldOnLoad:Built lamps:Restored limit:Built" },
            { typeof(DeployLimitClip), "moved:Reset closedTime:Built resolveWhole:LogOnce wholeClip:LogOnce builtTransforms:BehindFlag builtColors:BehindFlag builtLamps:BehindFlag builtExtendMotionSeconds:BehindFlag builtRetractMotionSeconds:BehindFlag" },
            { typeof(WheelDamageGhostInfo), "damaged:InGame partPersistentId:Built damagedTransforms:Built undamagedTransforms:Built" },
            { typeof(GimbalGhostInfo), "currentDeflection:Reset lookAtDeflection:InGame partPersistentId:Built gimbalTransforms:Built neutralRotations:Built gimbalRangeDegrees:Built lookAtConstraints:Built" },
            { typeof(ControlSurfaceGhostInfo), "currentDeflection:Reset moduleIndex:Built partPersistentId:Built surfaceTransforms:Built neutralRotations:Built flap:Built rangeDegrees:Built ignorePitch:Built ignoreYaw:Built ignoreRoll:Built" },
            { typeof(SunTrackingGhostInfo), "currentAngleDegrees:Reset hasAimed:Reset partPersistentId:Built moduleIndex:Built pivotTransform:Built neutralRotation:Built target:Built alignmentOffsetDegrees:Built mirrored:Built parentSigns:Built axisLocal:Built pitch:Built" },
            { typeof(SunPitchGhostInfo), "angleDegrees:Reset tilting:InGame holdsDeployedPose:InGame deployedRotation:InGame pivot:Built builtRotation:Built axisLocal:Built sign:Built minDegrees:Built maxDegrees:Built multiplier:Built offsetDegrees:Built degreesPerSecond:Built minBelowHorizon:Built startsWithinDegrees:Built" },
            { typeof(ConverterLoopGhostInfo), "active:InGame activeSinceUT:InGame partPersistentId:Built transforms:Built clipLengthSeconds:Built followsDeploy:Built colorClip:Built groupOrdinal:Built" },
            { typeof(ConverterClipGhostInfo), "active:InGame unfoldUT:InGame unfoldFrom:InGame foldUT:InGame foldFrom:InGame standsFolded:InGame writtenPosition:Written partPersistentId:Built unfold:Built run:Built fold:Built unfoldSeconds:Built foldSeconds:Built finishesFirstTurn:Built" },
            { typeof(SynthesizedMotionGhostInfos), "gimbals:Built controlSurfaces:Built sunTrackers:Built converterLoops:Built converterClips:Built modSpins:Built modClips:Built modPoses:Built modLamps:Built engineLights:Built attachedMeshes:Built kspWheels:Built" },
            { typeof(KspWheelGhostSet), "lastUT:Reset lastRotation:Reset yawRate:Reset compression:Reset parts:Built" },
            { typeof(KspWheelPartGhostInfo), "active:Redriven deployed:Redriven broken:Redriven deployFraction:Redriven partPersistentId:Built partRoot:Built rollers:Built steers:Built struts:Built sliders:Built belts:Built gear:Built constraints:Built springSum:Built folds:Built driveClips:Built" },
            { typeof(KspWheelDriveClip), "phase:Reset written:Reset writtenPosition:Written clip:Built besideFold:Built positions:Built forwards:Built leader:Built clipsPerMeter:Built wraps:Built" },
            { typeof(KspWheelRoller), "t:Built axisLocal:Built radius:Built position:Built forward:Built right:Built steer:Built" },
            { typeof(KspWheelSteer), "writtenDegrees:Written byGear:Built t:Built rest:Built axisLocal:Built maxDegrees:Built position:Built forward:Built right:Built" },
            { typeof(KspWheelBelt), "writtenOffset:Written renderer:Built length:Built direction:Built position:Built forward:Built" },
            { typeof(KspWheelGearRig), "writtenTime:Written writtenHang:Written writtenSteering:Written spec:Built strut:Built targetArm:Built target:Built targetRotator:Built wheelContainer:Built leftDoor:Built rightDoor:Built rearDoor:Built rearDoorFlip:Built strutRest:Built targetArmRest:Built containerRest:Built leftDoorRest:Built rightDoorRest:Built rearDoorRest:Built rearDoorFlipRest:Built containerPosition:Built extension:Built travel:Built" },
            { typeof(KspWheelStrut), "writtenLength:Written t:Built rest:Built perMeter:Built travel:Built offset:Built retractedPosition:Built deployStart:Built deployEnd:Built" },
            { typeof(KspWheelSlider), "writtenFraction:Written t:Built restPosition:Built restRotation:Built restScale:Built position:Built eulerAngles:Built scale:Built" },
            { typeof(ModClipGhostInfo), "spawnDeployed:InGame spawnLevel:InGame deployed:InGame level:InGame deployReadyUT:InGame segmentStartUT:InGame segmentStartPosition:InGame segmentTarget:InGame looping:InGame writtenPosition:Written partPersistentId:Built slot:Built kind:Built onlyWhileDeployed:Built runsToEnd:Built takesOver:Built write:Built followsFill:Built seconds:Built returnSeconds:Built deployDelay:Built limit:Built transforms:Built colors:Built" },
            { typeof(ModPoseGhostInfo), "spawnTarget:InGame target:InGame segmentStartUT:InGame segmentStartValue:InGame segmentRate:InGame writtenValue:Written partPersistentId:Built ordinal:Built transform:Built slides:Built before:Built baseAngles:Built anglesPerDegree:Built fromPosition:Built toPosition:Built fromRotation:Built toRotation:Built slideTurns:Built inMetres:Built round:Built unitsPerSecond:InGame backUnitsPerSecond:Built clip:Built partner:Built clipRest:Built clipPerUnit:Built balloon:Built spawnUnitsPerSecond:InGame steer:Reset clipFull:Built unitsPerSpeed:Built speedOrdinal:Built lookAtConstraints:Built after:Built minValue:Built maxValue:Built steerRange:Built ignorePitch:Built ignoreYaw:Built ignoreRoll:Built limitClip:Built groups:Built labels:Built emitters:Built heldClip:Built foldedValue:Built startsFolded:Built defaultTarget:Built spawnHeld:InGame held:InGame folded:InGame refolded:InGame shownFrom:Built armClips:Built armSeconds:Built restRotation:Built jumpsAtRest:Built followSeconds:Built bubble:Built effect:Built" },
            { typeof(SupercavityGhost), "nose:Built smallestRadius:Built largestRadius:Built tipRadius:Built lengthInRadii:Built straightInRadii:Built noseShare:Built flowShare:Built shell:Built mesh:Built foam:Built foamRepeat:Built foamSlow:Built foamFast:Built foamSlowSpeed:Built foamFastSpeed:Built jets:Built writtenSize:Written writtenFoamUT:Written writtenFoamOffset:Written" },
            { typeof(KerBalloonGhost), "balloon:Built rope:Built cap:Built ropeEnd:Built balloonRestPosition:Built balloonRestScale:Built balloonRestRotation:Built ropeRestScale:Built ropeRestRotation:Built minPressure:Built maxPressure:Built minScale:Built maxScale:Built" },
            { typeof(ModLampGhostInfo), "spawnOn:InGame spawnValue:InGame on:InGame value:InGame sinceUT:InGame fromLevel:InGame writtenLevel:Written writtenEnabled:Written partPersistentId:Built lamp:Built savedLamp:Built lights:Built onIntensities:Built glow:Built flashes:Built flashOn:Built flashOff:Built interval:Built brightenSpeed:Built dimSpeed:Built animationDim:Built clipSeconds:Built" },
            { typeof(EngineLightGhostInfo), "shown:Written shownPower:Written shownGlow:Written writtenLevel:Written partPersistentId:Built plan:Built light:Built engines:Built glow:Built" },
            { typeof(EngineLightPlan), "power:Built range:Built flicker:Built exhaustOffset:Built emissiveOffset:Built sideX:Built sideZ:Built emissiveMultiplier:Built emissive:Built exhaust:Built emissiveBase:Built emissiveLog:Built emissiveQuad:Built" },
            { typeof(ModLampGlow), "shownLamp:InGame writtenLevel:Written property:Built materials:Built" },
            { typeof(ModSpinGhostInfo), "spinning:Reset engineRunMask:Reset spawnSpinning:InGame blurred:InGame partPersistentId:Built bodies:Built followsEngine:Built standardBlades:Built blurredBlades:Built propeller:Built blurPower:Built rcsModuleIndex:Built rcsNozzles:Built" },
            { typeof(ModPoseLabel), "renderer:Built property:Built offsets:Built" },
            { typeof(PropellerGhostInfo), "motion:Built propeller:Built propellerRest:Built disc:Built discRest:Built blades:Built discs:Built discShown:InGame" },
            { typeof(PropellerMotion), "startUT:Reset startShare:Reset target:Reset startBladeAngle:Reset startDiscAngle:Reset bladeRate:Built discRate:Built discFrom:Built discTurnsPropeller:Built response:Built gain:Built loss:Built followsPower:Built idleShare:Built" },
            { typeof(ModSpinBody), "segmentStartUT:Reset segmentStartAngle:Reset segmentStartRate:Reset segmentTargetRate:Reset segmentEndAngle:Reset unwindRate:Built limitDegrees:Built writtenAngle:Written t:Built restRotation:Built axisLocal:Built posedByClip:Built degreesPerSecond:Built acceleration:Built" },
            { typeof(GhostRepaintInfo), "shownPaint:InGame partNode:Built partName:Built looks:Built" },
            { typeof(LightGhostInfo), "level:InGame lensFlareWritten:Written lensFlareWrittenOn:Written partPersistentId:Built lights:Built lensMaterials:Built lensOnColor:Built flareMaterials:Built stockDriven:Built onIntensities:Built brightenSpeed:Built dimSpeed:Built animationDim:Built kerbalLamp:Built waterfallFx:Built" },
            { typeof(WaterfallLightFxSet), "appliedLight:Redriven appliedAir:Redriven airInput:Redriven drives:Built roots:Built materials:Built usesAir:Built controllerLightDriven:Built controllerLightAuthoredIntensity:Built" },
            { typeof(WaterfallLightFxDrive), "written:Redriven lastValue:Redriven lastDrawn:Redriven renderer:Built material:Built property:Built testIntensity:Built initial:Built steps:Built" },
            { typeof(GhostWaterfallPlumes), "sets:Built pulses:Built usesAir:Built usesEngineEvents:Built startsAtSplit:Restart hidden:Carry hdr:Carry ticks:LogOnce worstTicks:LogOnce frames:LogOnce written:LogOnce lastReport:LogOnce" },
            { typeof(WaterfallPlumeSet), "snap:Redriven anyVisible:Redriven random:Redriven partPersistentId:Built partName:Built plan:Built controllers:Built instances:Built materials:Built sorted:Built mixedBlend:Built missingTargets:Built" },
            { typeof(WaterfallPlumeController), "values:Redriven pushed:Redriven plan:Built engine:Built rcs:Built nozzles:Built engineModuleIndex:Built engineModuleIndices:Built engines:Built rcsModuleIndex:Built speedX:Built speedY:Built seed:Built" },
            { typeof(WaterfallPlumeInstance), "groupHidden:Redriven groupStale:Redriven visible:Redriven hidden:Redriven plan:Built index:Built lightScale:Built root:Built intensity:Built others:Built plainRenderers:Built plainLights:Built plain:Built" },
            { typeof(WaterfallPlumeDrive), "last:Redriven written:Redriven drawn:Redriven plan:Built transform:Built renderer:Built material:Built light:Built propertyId:Built initial:Built" },
            { typeof(GhostPulseEngine), "running:Redriven progress:Redriven sequence:Redriven clipSeconds:Redriven clipRate:Redriven steady:Redriven interval:Redriven emitting:Redriven sail:Built partPersistentId:Built engineModuleIndex:Built plan:Built effects:Built clip:Built lookAtConstraints:Built others:Built light:Built emissive:Built engine:Built" },
            { typeof(GhostPulseEffect), "plan:Built controllers:Built colors:Built" },
            { typeof(GhostAnimatedColor), "writtenLevel:Written moduleId:Built colors:Built" },
            { typeof(ColorChangerGhostInfo), "peakCharIntensity:Reset partPersistentId:Built changerNumber:Built shaderProperty:Built isCabinLight:Built isAblationChar:Built materials:Built throttleGlow:Built throttleGlowUnder:Built throttleGlowCarriers:Built" },
            { typeof(HeatGhostInfo), "partPersistentId:Built transforms:Built materialStates:Built nozzleGlows:Built throttleGlowsOnly:Built heatClipMissing:Built" },
            { typeof(JettisonGhostInfo), "shroudHidden:InGame partPersistentId:Built jettisonTransforms:Built spawnHiddenTransforms:Built partName:Built carrierAttachIndex:Built carrierPartPersistentId:Built carriedTransforms:Built carriedShroudNames:Built" },
            { typeof(ParachuteGhostInfo), "canopyAimStage:InGame canopyAimSeeded:InGame canopyAimWorldRot:BehindFlag canopyAimUT:BehindFlag canopyAimLastSource:BehindFlag growthStage:InGame growthStartUT:InGame growthProgress:InGame partPersistentId:Built canopyTransform:Built capTransform:Built deployedCanopyScale:Built deployedCanopyPos:Built deployedCanopyRot:Built semiDeployedCanopyScale:Built semiDeployedCanopyPos:Built semiDeployedCanopyRot:Built semiDeployedSampled:Built stowedCanopyScale:Built stowedCanopyPos:Built stowedCanopyRot:Built canopyBones:Built partTransform:Built aimCanopy:Built invertCanopy:Built rotationSpeedDegPerSec:Built spreadAngleDeg:Built symmetryCount:Built semiGrowth:Built deployedGrowth:Built canopyIndex:Built isRealChute:Built realChuteCanopiesOnPart:Built forcedOrientationDeg:Built shownStage:InGame chainedDeployedStartUT:InGame" },
            { typeof(FairingGhostInfo), "partPersistentId:Built fairingMeshObject:Built shellBuiltByStockPanels:Built structureNodes:Built" },
            { typeof(CompoundPartGhostInfo), "partPersistentId:Built targetPersistentId:Built partTransform:Built linkPieces:Built" },
            { typeof(LaunchDustInfo), "lastIntensity:Carry terrain:Built water:Built terrainUnavailable:Built waterUnavailable:Built" },
            { typeof(GhostContrailSet), "listedFrame:Redriven drawn:Redriven watched:Redriven playbackUT:Redriven bodyName:Redriven recIdx:Redriven lastStep:Carry lastPlaybackUT:Carry lastSpot:Carry nextEmitUT:Carry nozzles:Built" },
            { typeof(GhostContrailNozzle), "trail:Carry points:Carry engine:Built source:Built width:Built" },
            { typeof(EvaJetpackPlumeInfo), "plumeObject:Built particles:Built" },
            { typeof(ReentryFxInfo), "lastIntensity:Carry aeroState:Carry lastInputs:Carry fullFireFrame:Carry lastSeenAeroRegime:Carry lastLoggedAeroRegime:LogOnce aeroRegimeChangesUnlogged:LogOnce regimeLogKey:LogOnce regimeLogKeyIdx:LogOnce intensityLogKey:LogOnce intensityLogKeyIdx:LogOnce sheathMaterialsLogged:LogOnce sheathLogKey:LogOnce sheathLogKeyIdx:LogOnce lastSheathDecision:LogOnce fireflyStrength:Carry fireRestarts:Carry isolationArmed:Carry fireHiddenForIsolation:Carry fireShellMeshes:InGame glowMaterials:Built vesselLength:Built tiledShip:Carry" },
            { typeof(NozzleGlowInfo), "modulePowers:Restart initialLevel:Restored initialUT:Restored initialRamp:Restored basePower:Restored writtenBy:Restored builtValuesKept:Built builtLevel:Built builtRamp:Built builtUT:Built startLevel:Restart startRamp:Restart targetLevel:Restart startUT:Restart writtenLevel:Written partPersistentId:Built moduleName:Built animationName:Built isRcs:Built moduleKeys:Built powerScale:Built approachRate:Built colors:Built vesselThrottleUnrecorded:Built vesselThrottle:Built isColorChanger:Built samples:Built under:Built carriers:Built setterOrder:Built rampOrder:Built ramps:Built rampRate:Built settledShowsScalar:Built rampsToLevel:Built pose:Built spin:Built drive:Built" },
            { typeof(GhostB9ClipDrive), "lit:Restart machRead:Restart mach:Redriven litAtStart:Built litBefore:Restored kind:Built throttlePrimary:Built throttleSecondary:Built machPrimary:Built machSecondary:Built shutdownState:Built idleState:Built idleThreshold:Built secondMode:Built closedState:Built open:Built" },
            { typeof(NozzlePoseClip), "startWeight:Restart targetWeight:Restart weightUT:Restart writtenLevel:Written writtenWeight:Restart layer:Built weighted:Built weightRate:Built transforms:Built tracks:Built" },
            { typeof(EngineSpin), "startPhase:Restart writtenPhase:Restart baseSpeed:Built speedMult:Built clipSeconds:Built transforms:Built" },
        };

        // What a part info holds in lists and playback only reads. A type that playback writes
        // belongs in the table above.
        private static readonly HashSet<Type> ReadOnlyAfterBuild = new HashSet<Type>
        {
            typeof(GhostEngineFxRule), typeof(GhostEngineFxCurves), typeof(GhostFxCurve), typeof(GhostSurfaceFxSource),
            typeof(ServoAttachConfig), typeof(ServoFollower), typeof(InfernalJointGhostInfo), typeof(InfernalMeshHalf), typeof(LookAtConstraintGhostInfo),
            typeof(ConverterLoopTransformState), typeof(WaterfallFloatStep), typeof(ThrottleGlowCurve),
            typeof(CanopyBonePose), typeof(CanopyGrowthCurve), typeof(CanopyBoneCurve),
            typeof(NozzlePoseTrack), typeof(FairingStructureNodeGhostInfo), typeof(DeploySharedTransform),
            typeof(ModClipTransform), typeof(ModClipColor), typeof(AttachedMeshGhostInfo), typeof(AttachedMeshGroup),
            typeof(WaterfallPlumeModulePlan), typeof(WaterfallPlumeEffectPlan), typeof(WaterfallPlumeDrivePlan),
            typeof(WaterfallControllerPlan), typeof(KspWheelGearSpec), typeof(PulseEnginePlan), typeof(PulseChargePlan), typeof(PulseEffectPlan),
        };

        public GhostSeamHandoverStateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static FieldInfo[] FieldsOf(Type type) => type.GetFields(Instance);

        private static string FieldName(FieldInfo f)
            => f.Name.StartsWith("<", StringComparison.Ordinal) ? f.Name.Substring(1, f.Name.IndexOf('>') - 1) : f.Name;

        private static object SentinelFor(Type type)
        {
            if (type == typeof(string)) return "sentinel";
            if (type == typeof(bool)) return true;
            if (type == typeof(object)) return new object();
            // Boxed, a nullable is its value: the framework on Windows cannot set the fields of one.
            if (Nullable.GetUnderlyingType(type) is Type value) return SentinelFor(value);
            if (type.IsEnum) return Enum.ToObject(type, 1);
            if (type.IsPrimitive) return Convert.ChangeType(7, type, System.Globalization.CultureInfo.InvariantCulture);
            if (type.IsArray) return Array.CreateInstance(type.GetElementType(), 1);
            if (type == typeof(Action<double>)) return new Action<double>(_ => { });
            if (type == typeof(Func<List<DeployableTransformState>>)) return new Func<List<DeployableTransformState>>(() => null);
            if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type)) return Activator.CreateInstance(type);
            object boxed = FormatterServices.GetUninitializedObject(type);
            if (type.IsValueType)
            {
                FieldInfo first = FieldsOf(type).FirstOrDefault(f => f.FieldType.IsPrimitive && f.FieldType != typeof(bool))
                    ?? FieldsOf(type).FirstOrDefault(f => f.FieldType == typeof(bool))
                    ?? FieldsOf(type).FirstOrDefault(f => f.FieldType == typeof(string));
                first?.SetValue(boxed, SentinelFor(first.FieldType));
            }
            return boxed;
        }

        private static bool SameValue(object a, object b)
            => a == null || b == null ? ReferenceEquals(a, b)
                : a.GetType().IsValueType || a is string ? a.Equals(b) : ReferenceEquals(a, b);

        /// <summary>A state whose every field differs from a new state's.</summary>
        private static GhostPlaybackState FilledState()
        {
            var state = new GhostPlaybackState();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
                f.SetValue(state, SentinelFor(f.FieldType));
            return state;
        }

        [Fact]
        public void EveryStateField_HasADecision()
        {
            var actual = FieldsOf(typeof(GhostPlaybackState)).Select(FieldName).OrderBy(n => n, StringComparer.Ordinal);
            Assert.Equal(StateFields.Keys.OrderBy(n => n, StringComparer.Ordinal), actual);
        }

        [Fact]
        public void EveryPartInfoField_HasADecision()
        {
            var problems = new List<string>();
            foreach (var kvp in PartInfoFields)
            {
                var declared = new HashSet<string>(kvp.Value.Split(' ').Select(e => e.Split(':')[0]));
                var actual = new HashSet<string>(FieldsOf(kvp.Key).Select(FieldName));
                problems.AddRange(actual.Except(declared).Select(n => kvp.Key.Name + "." + n + " has no decision"));
                problems.AddRange(declared.Except(actual).Select(n => kvp.Key.Name + "." + n + " is gone"));
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        private static object WithOneEntry(object collection)
        {
            Type type = collection.GetType();
            if (!type.IsGenericType || !typeof(IEnumerable).IsAssignableFrom(type)) return collection;
            type.GetMethod("Add", type.GetGenericArguments()).Invoke(
                collection, type.GetGenericArguments().Select(SentinelFor).ToArray());
            return collection;
        }

        private static List<string> DifferencesWith(Type type, FieldInfo field, string flag)
        {
            object kept = Activator.CreateInstance(type, true), fresh = Activator.CreateInstance(type, true);
            field.SetValue(kept, field.FieldType == typeof(bool) ? !(bool)field.GetValue(fresh) : WithOneEntry(SentinelFor(field.FieldType)));
            if (flag != null)
            {
                FieldInfo f = type.GetField(flag, Instance);
                object on = SentinelFor(f.FieldType);
                f.SetValue(kept, on);
                f.SetValue(fresh, on);
            }
            var differences = new List<string>();
            InGameTests.GhostLookComparer.CompareValues(kept, fresh, type.Name, differences);
            return differences;
        }

        /// <summary>The in-game cells must not call a leftover number a difference when nothing
        /// reads it, and must see every other field: one row at a time, over the real types.</summary>
        [Fact]
        public void TheInGameComparison_SeesEveryField_ButTheOnesNothingReads()
        {
            var problems = new List<string>();
            var behindFlag = new HashSet<string>();
            foreach (var kvp in PartInfoFields)
            {
                // Entry glow, launch dust, Waterfall plumes and a jet's trail run on over a seam and are not compared.
                if (kvp.Key == typeof(ReentryFxInfo) || kvp.Key == typeof(LaunchDustInfo)
                    || kvp.Key == typeof(GhostContrailSet) || kvp.Key == typeof(GhostContrailNozzle)
                    || kvp.Key == typeof(GhostWaterfallPlumes) || kvp.Key.Name.StartsWith("WaterfallPlume", StringComparison.Ordinal)) continue;
                foreach (FieldInfo field in FieldsOf(kvp.Key))
                {
                    // Whether a Unity object is there cannot be asked headless.
                    if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType)) continue;
                    string name = kvp.Key.Name + "." + FieldName(field);
                    string category = kvp.Value.Split(' ').Single(e => e.StartsWith(FieldName(field) + ":", StringComparison.Ordinal)).Split(':')[1];
                    bool unread = category == "BehindFlag" || category == "Written" || category == "LogOnce";
                    bool seen = DifferencesWith(kvp.Key, field, null).Count > 0;
                    if (seen == unread) problems.Add(name + (seen ? " is compared with nothing to read it" : " is not compared"));
                    if (category != "BehindFlag") continue;
                    behindFlag.Add(FieldName(field));
                    if (!InGameTests.GhostLookComparer.ReadOnlyWhile.TryGetValue(FieldName(field), out string flag))
                        problems.Add(name + " names no flag");
                    else if (DifferencesWith(kvp.Key, field, flag).Count == 0)
                        problems.Add(name + " is not compared while " + flag + " is on");
                }
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            Assert.Equal(InGameTests.GhostLookComparer.ReadOnlyWhile.Keys.OrderBy(k => k, StringComparer.Ordinal),
                behindFlag.OrderBy(k => k, StringComparer.Ordinal));
        }

        /// <summary>What the move keeps beside the part infos: caches of an engine that is out, an
        /// emptied list and the rest are no difference in game. The seven named here are, and a
        /// fresh build has them alike: facts of the object, or set again in the first frame.</summary>
        [Fact]
        public void TheInGameComparison_OfAMovedState_SeesOnlyWhatAFreshBuildHasToo()
        {
            var from = new GhostPlaybackState();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
            {
                Type t = f.FieldType;
                while (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t)) t = t.GetGenericArguments().Last();
                if (StateFields[FieldName(f)] != Decision.Carry || typeof(UnityEngine.Object).IsAssignableFrom(t)) continue;
                if (t != f.FieldType || !t.IsClass || t == typeof(string)) f.SetValue(from, SentinelFor(f.FieldType));
            }
            var to = new GhostPlaybackState();
            GhostPlaybackLogic.MoveBuiltGhostForSeam(from, to);
            GhostPlaybackLogic.ResetHandedOverNumbers(to);

            var differences = new List<string>();
            InGameTests.GhostLookComparer.CompareValues(to, new GhostPlaybackState { deferVisibilityUntilPlaybackSync = true }, "state", differences);

            Assert.Equal(new[]
            {
                "atmosphereFactor", "audioMuted", "distanceLodReduced", "evaJetpackPlumeUnavailable",
                "rcsSuppressed", "visualFxSuppressed", "waterfallAirLightFxCount",
            }, differences.Select(d => d.Split(' ')[0].Split('.').Last()).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void EveryPartInfoTypeOfTheState_IsInTheTable()
        {
            var held = new HashSet<Type>();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
            {
                if (StateFields[FieldName(f)] != Decision.Carry) continue;
                Type t = f.FieldType;
                while (t.IsGenericType) t = t.GetGenericArguments().Last();
                if (t.IsClass && t.Namespace == "Parsek") held.Add(t);
            }
            // The baselines are read from the snapshot at build and never written again.
            held.Remove(typeof(SnapshotPartBaseline));
            // And what those infos hold themselves: a smoke trail's fade lives in a list of its engine.
            foreach (Type info in PartInfoFields.Keys)
            {
                // Entry glow and launch dust run on over a seam whole.
                if (info == typeof(ReentryFxInfo) || info == typeof(LaunchDustInfo)) continue;
                foreach (FieldInfo f in FieldsOf(info))
                {
                    Type t = f.FieldType;
                    while (t.IsGenericType || t.IsArray) t = t.IsArray ? t.GetElementType() : t.GetGenericArguments().Last();
                    if (t.IsClass && t.Namespace == "Parsek" && !ReadOnlyAfterBuild.Contains(t)) held.Add(t);
                }
            }
            Assert.Empty(held.Where(t => !PartInfoFields.ContainsKey(t)).Select(t => t.Name));
        }

        [Fact]
        public void Move_CarriesWhatTheTableCarries_AndNothingElse()
        {
            GhostPlaybackState from = FilledState();
            var before = FieldsOf(typeof(GhostPlaybackState)).ToDictionary(FieldName, f => f.GetValue(from));
            var to = new GhostPlaybackState();
            var fresh = new GhostPlaybackState();

            GhostPlaybackLogic.MoveBuiltGhostForSeam(from, to);

            var problems = new List<string>();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
            {
                string name = FieldName(f);
                bool carried = StateFields[name] == Decision.Carry;
                Assert.False(SameValue(before[name], f.GetValue(fresh)), name + ": the sentinel is the default");
                if (!SameValue(f.GetValue(to), carried ? before[name] : f.GetValue(fresh)))
                    problems.Add(name + (carried ? " was not carried" : " was carried"));
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        [Fact]
        public void Move_LeavesTheEndedPieceNoHoldOnTheGhost()
        {
            GhostPlaybackState from = FilledState();
            GhostPlaybackLogic.MoveBuiltGhostForSeam(from, new GhostPlaybackState());

            var held = new List<string>();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
            {
                Type t = f.FieldType;
                bool bound = StateFields[FieldName(f)] == Decision.Carry && !t.IsValueType && t != typeof(string);
                if ((bound || typeof(UnityEngine.Object).IsAssignableFrom(t)) && f.GetValue(from) != null)
                    held.Add(FieldName(f));
            }
            Assert.Empty(held);
            Assert.Null(from.partTree);
            Assert.Null(from.decoupleSnapshot);
            Assert.Null(from.logicalPartIds);
        }

        [Fact]
        public void ResetNumbers_KeepsTheObjectFlags_AndTheRestIsANewState()
        {
            GhostPlaybackState from = FilledState();
            var to = new GhostPlaybackState();
            GhostPlaybackLogic.MoveBuiltGhostForSeam(from, to);
            var moved = FieldsOf(typeof(GhostPlaybackState)).ToDictionary(FieldName, f => f.GetValue(to));

            GhostPlaybackLogic.ResetHandedOverNumbers(to);

            var problems = new List<string>();
            foreach (FieldInfo f in FieldsOf(typeof(GhostPlaybackState)))
            {
                string name = FieldName(f);
                if (name == "lightPlaybackStates" || name == "deferVisibilityUntilPlaybackSync") continue;
                if (!SameValue(f.GetValue(to), moved[name])) problems.Add(name);
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            Assert.NotNull(to.lightPlaybackStates);
        }

        [Fact]
        public void ResetNumbers_PutsEveryResetPartFieldBackToItsDefault()
        {
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { { 1, Filled<EngineGhostInfo>() } },
                rcsInfos = new Dictionary<ulong, RcsGhostInfo> { { 1, Filled<RcsGhostInfo>() } },
                audioInfos = new Dictionary<ulong, AudioGhostInfo> { { 1, Filled<AudioGhostInfo>() } },
                roboticInfos = new Dictionary<ulong, RoboticGhostInfo> { { 1, Filled<RoboticGhostInfo>() } },
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { 1, Filled<DeployableGhostInfo>() } },
                colorChangerInfos = new Dictionary<uint, List<ColorChangerGhostInfo>>
                { { 1, new List<ColorChangerGhostInfo> { Filled<ColorChangerGhostInfo>() } } },
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos
                {
                    gimbals = new List<GimbalGhostInfo> { Filled<GimbalGhostInfo>() },
                    controlSurfaces = new List<ControlSurfaceGhostInfo> { Filled<ControlSurfaceGhostInfo>() },
                    sunTrackers = new List<SunTrackingGhostInfo> { Filled<SunTrackingGhostInfo>() },
                    modSpins = new List<ModSpinGhostInfo> { Filled<ModSpinGhostInfo>() },
                    kspWheels = Filled<KspWheelGhostSet>(),
                },
            };

            state.engineInfos[1].smokeTrailFades.Add(Filled<GhostSmokeTrailFade>());

            // A part with several deploy modules: the second clip is reached through the list only.
            var secondClip = Filled<DeployableGhostInfo>();
            var clips = new List<DeployableGhostInfo> { state.deployableInfos[1], secondClip };
            state.deployableInfos[1].clips = secondClip.clips = clips;
            // A clip the game holds after a load; the other kind is in DeployClipsTests.
            state.deployableInfos[1].notHeldOnLoad = secondClip.notHeldOnLoad = false;

            state.synthesizedMotionInfos.modSpins[0].bodies.Add(Filled<ModSpinBody>());
            state.synthesizedMotionInfos.modSpins[0].propeller = new PropellerGhostInfo { motion = Filled<PropellerMotion>() };

            var wheels = new KspWheelPartGhostInfo();
            wheels.driveClips.Add(Filled<KspWheelDriveClip>());
            state.synthesizedMotionInfos.kspWheels.parts.Add(wheels);

            GhostPlaybackLogic.ResetHandedOverNumbers(state);

            AssertResetFields(state.synthesizedMotionInfos.modSpins[0], new ModSpinGhostInfo());
            AssertResetFields(state.synthesizedMotionInfos.modSpins[0].bodies[0], new ModSpinBody());
            AssertResetFields(state.synthesizedMotionInfos.modSpins[0].propeller.motion, new PropellerMotion());
            AssertResetFields(state.synthesizedMotionInfos.kspWheels, new KspWheelGhostSet());
            AssertResetFields(wheels.driveClips[0], new KspWheelDriveClip());
            AssertResetFields(state.engineInfos[1], new EngineGhostInfo());
            AssertResetFields(state.engineInfos[1].smokeTrailFades[0], new GhostSmokeTrailFade());
            AssertResetFields(state.rcsInfos[1], new RcsGhostInfo());
            AssertResetFields(state.audioInfos[1], new AudioGhostInfo());
            AssertResetFields(state.roboticInfos[1], new RoboticGhostInfo());
            AssertResetFields(state.deployableInfos[1], new DeployableGhostInfo());
            Assert.False(secondClip.transitionActive);
            Assert.True(double.IsNaN(secondClip.transitionEventUT) && double.IsNaN(secondClip.poseReleasedUT));
            AssertResetFields(state.colorChangerInfos[1][0], new ColorChangerGhostInfo());
            AssertResetFields(state.synthesizedMotionInfos.gimbals[0], new GimbalGhostInfo());
            AssertResetFields(state.synthesizedMotionInfos.controlSurfaces[0], new ControlSurfaceGhostInfo());
            AssertResetFields(state.synthesizedMotionInfos.sunTrackers[0], new SunTrackingGhostInfo());
        }

        private static T Filled<T>() where T : new()
        {
            var info = new T();
            foreach (FieldInfo f in FieldsOf(typeof(T)))
                f.SetValue(info, SentinelFor(f.FieldType));
            return info;
        }

        private static void AssertResetFields<T>(T actual, T fresh)
        {
            int reset = 0;
            foreach (string entry in PartInfoFields[typeof(T)].Split(' '))
            {
                string[] parts = entry.Split(':');
                if (parts[1] != "Reset") continue;
                FieldInfo f = typeof(T).GetField(parts[0], Instance);
                Assert.True(SameValue(f.GetValue(actual), f.GetValue(fresh)),
                    typeof(T).Name + "." + parts[0] + " keeps the piece before: " + f.GetValue(actual));
                reset++;
            }
            Assert.True(reset > 0, typeof(T).Name + " has no Reset row");
        }

        [Fact]
        public void ResetNumbers_OneDefaultEntryALamp()
        {
            var state = new GhostPlaybackState
            {
                lightInfos = new Dictionary<uint, LightGhostInfo> { { 5, new LightGhostInfo() }, { 9, new LightGhostInfo() } },
            };
            GhostPlaybackLogic.ResetHandedOverNumbers(state);
            Assert.Equal(new uint[] { 5, 9 }, state.lightPlaybackStates.Keys.OrderBy(k => k));
            Assert.All(state.lightPlaybackStates.Values, p => Assert.False(p.isOn || p.blinkEnabled));
        }

        [Fact]
        public void ResetNumbers_KeepsTheLiveEntryGlowAndDust()
        {
            var state = new GhostPlaybackState
            {
                reentryFxInfo = new ReentryFxInfo { lastIntensity = 0.6f },
                launchDustInfo = new LaunchDustInfo { lastIntensity = 0.4f },
            };
            GhostPlaybackLogic.ResetHandedOverNumbers(state);
            Assert.Equal(0.6f, state.reentryFxInfo.lastIntensity);
            Assert.Equal(0.4f, state.launchDustInfo.lastIntensity);
        }

        [Theory]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        public void ABuiltEntryEffect_IsNeverBuiltASecondTime(bool built, bool potential, bool pending)
            => Assert.Equal(pending, GhostPlaybackEngine.NeedsReentryFxBuild(built, potential));

        private static List<string> DifferencesBetween(object handedOver, object fresh)
        {
            var differences = new List<string>();
            InGameTests.GhostLookComparer.CompareValues(handedOver, fresh, handedOver.GetType().Name, differences);
            return differences;
        }

        /// <summary>The piece before left its smoke hidden (vacuum) or tinted (thin air).</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void ASmokeTrail_StartsWithNoFadeWritten(int leftAt)
        {
            Func<int, EngineGhostInfo> engine = level => new EngineGhostInfo
            { smokeTrailFades = { new GhostSmokeTrailFade { fadeStartDns = 0.1f, appliedLevel = level } } };
            var state = new GhostPlaybackState
            { engineInfos = new Dictionary<ulong, EngineGhostInfo> { { 1, engine(leftAt) } } };

            GhostPlaybackLogic.ResetHandedOverNumbers(state);

            Assert.Empty(DifferencesBetween(state.engineInfos[1], engine(-1)));
        }

        /// <summary>The steps of ResetHandedOverGhost that write the number, in its order (the order
        /// is held by GhostSeamHandoverTests.Wiring). A landing leg's suspension is the first row.</summary>
        [Theory]
        [InlineData("ModuleWheelSuspension", false, -0.95f, 0f, -0.95f)]
        [InlineData("ModuleRoboticServoPiston", false, 0.4f, 0f, 0.4f)]
        [InlineData("ModuleRoboticServoPiston", true, 0.4f, 1.5f, 1.5f)]
        public void AServo_StartsFromTheNumberAFreshBuildStartsFrom(
            string module, bool posedBySnapshot, float prefabValue, float spawnValue, float freshValue)
        {
            Func<float, RoboticGhostInfo> servo = value => new RoboticGhostInfo
            {
                partPersistentId = 5, moduleName = module, visualMode = RoboticVisualMode.Linear,
                builtValue = prefabValue, spawnValue = spawnValue, hasSnapshotBaseline = posedBySnapshot,
                currentValue = value,
            };
            RoboticGhostInfo moved = servo(0.8f);
            moved.active = true;
            moved.lastUpdateUT = 150.0;
            var state = new GhostPlaybackState
            { roboticInfos = new Dictionary<ulong, RoboticGhostInfo> { { 1, moved } } };

            GhostPlaybackLogic.ResetHandedOverNumbers(state);
            GhostPlaybackLogic.RestoreRoboticSpawnBaselines(state);
            GhostPlaybackLogic.RestoreBuiltServoValues(state);

            Assert.Empty(DifferencesBetween(moved, servo(freshValue)));
        }

        /// <summary>A power under the recorder's deadband is recorded with the nozzles that fire and
        /// draws nothing; when it rises, the recording does not name the nozzles again. A hand-over
        /// in between that forgot them would light all eight (seam cd455703 of the Mun save).</summary>
        [Fact]
        public void AFaintThrusterAtTheSeam_LightsItsOwnNozzlesWhenThePowerRises()
        {
            Func<RcsGhostInfo> pod = () => new RcsGhostInfo
            { partPersistentId = 5, recordedNozzles = 8, activeNozzles = 8, maskUsable = true, mappedNozzleMask = 0xFF };
            Func<RcsGhostInfo, GhostPlaybackState> ghost = info => new GhostPlaybackState
            {
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                { { FlightRecorder.EncodeEngineKey(info.partPersistentId, 0), info } },
            };
            Action<GhostPlaybackState> seamEvents = s =>
            {
                GhostPlaybackLogic.ApplyRcsNozzleMaskWithOutcome(s, new PartEvent
                { partPersistentId = 5, eventType = PartEventType.RCSNozzles, value = 55f });
                GhostPlaybackLogic.SetRcsEmission(s, new PartEvent
                { partPersistentId = 5, eventType = PartEventType.RCSActivated, value = 0.028f }, 0.028f);
            };
            Action<GhostPlaybackState> powerRises = s => GhostPlaybackLogic.SetRcsEmission(s, new PartEvent
            { partPersistentId = 5, eventType = PartEventType.RCSThrottle, value = 0.4f }, 0.4f);

            GhostPlaybackState fresh = ghost(pod());
            seamEvents(fresh);

            GhostPlaybackState handedOver = ghost(pod());
            handedOver.rcsInfos.Values.First().nozzleMask = 0xC3;
            handedOver.rcsInfos.Values.First().currentPower = 0.7f;
            GhostPlaybackLogic.ResetHandedOverNumbers(handedOver);
            seamEvents(handedOver);
            GhostPlaybackLogic.StopThrustersLeftOff(handedOver);

            RcsGhostInfo kept = handedOver.rcsInfos.Values.First(), built = fresh.rcsInfos.Values.First();
            Assert.Equal(0f, kept.currentPower);
            Assert.Empty(DifferencesBetween(kept, built));
            powerRises(fresh);
            powerRises(handedOver);
            Assert.Equal(55, GhostPlaybackLogic.ResolveRcsDrawnNozzleMask(built));
            Assert.Equal(55, GhostPlaybackLogic.ResolveRcsDrawnNozzleMask(kept));
        }

        [Fact]
        public void RecordedSurfaceDeflection_GoesBackToTheBuiltPose()
        {
            var built = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f);
            var rewritten = new Quaternion(0.5f, 0.5f, 0.5f, 0.5f);
            var info = new DeployableGhostInfo
            {
                transforms = new List<DeployableTransformState> { new DeployableTransformState { deployedRot = rewritten } },
                clipLengthSeconds = 4f,
                surfaceClipAngleDeg = 40f,
                builtSurfaceDeployedRots = new[] { built },
                builtSurfaceClipLengthSeconds = 2f,
                builtSurfaceClipAngleDeg = 20f,
            };
            var state = new GhostPlaybackState
            { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { 1, info } } };

            GhostPlaybackLogic.ResetHandedOverNumbers(state);

            Assert.True(built.Equals(info.transforms[0].deployedRot));
            Assert.Equal(2f, info.clipLengthSeconds);
            Assert.Equal(20f, info.surfaceClipAngleDeg);
            Assert.Null(info.builtSurfaceDeployedRots);
        }

        [Fact]
        public void NozzleGlow_ALaterBindStartsFromTheBuiltValues()
        {
            var glow = new NozzleGlowInfo { initialLevel = 0.7f, initialRamp = 0.3f, initialUT = 120.0 };
            GhostPlaybackLogic.RestoreNozzleGlowBuiltValues(glow);
            // What the first bind and the orphan auto-start do to it.
            glow.initialLevel = 0f;
            glow.initialRamp = 0f;
            glow.initialUT = double.NaN;
            glow.basePower = 1f;
            glow.writtenBy = new NozzleGlowInfo();

            GhostPlaybackLogic.RestoreNozzleGlowBuiltValues(glow);

            Assert.Equal(0.7f, glow.initialLevel);
            Assert.Equal(0.3f, glow.initialRamp);
            Assert.Equal(120.0, glow.initialUT);
            Assert.Equal(0f, glow.basePower);
            Assert.Null(glow.writtenBy);
        }
    }
}
