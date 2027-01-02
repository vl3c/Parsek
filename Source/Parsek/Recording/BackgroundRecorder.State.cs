using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    internal partial class BackgroundRecorder
    {
        #region Inner Classes

        // INVARIANT: on-rails BG vessels never produce env-classified per-frame TrackSections.
        // This class deliberately omits the `currentTrackSection` / `trackSections` /
        // `environmentHysteresis` fields that BackgroundVesselState (loaded mode) carries.
        // An on-rails BG vessel grazing atmosphere across N orbits therefore cannot generate
        // optimizer-splittable Atmospheric<->ExoBallistic toggles. The packed path may emit
        // OrbitalCheckpoint sections when closed orbit segments are committed, but those
        // sections are orbit-only bridge payloads, not per-frame environment classifications.
        // See `OnBackgroundPhysicsFrame`'s early-return on `bgVessel.packed`. Adding a
        // TrackSection field or EnvironmentHysteresis here would resurrect the eccentric-orbit
        // chain-explosion failure mode flagged in
        // `docs/dev/research/extending-rewind-to-stable-leaves.md` §S16; do not.
        //
        // `packedInsideAtmosphere` is a fixed fact of the on-rails span, not a classification:
        // it is set once when the span opens (pack / backgrounding below the atmosphere top),
        // kept through every warp checkpoint and time-jump re-capture, and cleared only at an
        // SOI change (a new body). Every checkpoint section the span closes carries the one
        // label it implies (Atmospheric while set, ExoBallistic otherwise), so the span can
        // never toggle environments however its conic dips in and out of the atmosphere.
        private class BackgroundOnRailsState
        {
            public uint vesselPid;
            public string recordingId;
            public bool hasOpenOrbitSegment;
            public OrbitSegment currentOrbitSegment;
            public bool packedInsideAtmosphere;
            public bool isLanded;
            public double lastExplicitEndUpdate;
            /// <summary>Where the ship stands while the span is on the ground (landed, splashed
            /// or on the pad); null while it coasts. Not saved: read again after a load.</summary>
            public SurfacePosition? groundPlace;
            /// <summary>When a coasting ship was put on the ground, until the next look writes the
            /// stay that began there.</summary>
            public double? groundStayStartUT;
        }

        private class BackgroundVesselState
        {
            public uint vesselPid;
            public string recordingId;

            // Adaptive sampling state
            public double lastRecordedUT = -1;
            public Vector3 lastRecordedVelocity;
            public Quaternion lastWorldRotation;
            public bool hasLastWorldRotation;

            // Proximity-based sample interval tracking
            public double currentSampleInterval = ProximityRateSelector.UnsetInterval;
            public double highFidelitySamplingUntilUT = double.NaN;
            public string highFidelitySamplingReason;
            public bool loggedFirstDebrisOrdinarySample;

            // Part event tracking (mirrors FlightRecorder's instance fields)
            // parachuteStates: 0=stowed/active, 1=semi, 2=deployed, 3=cut — see
            // FlightRecorder.ClassifyParachuteState, the single source of that encoding.
            public Dictionary<uint, int> parachuteStates = new Dictionary<uint, int>();
            // The same states per RealChute canopy, keyed FlightRecorder.EncodeEngineKey(pid, canopy).
            public Dictionary<ulong, int> realChuteCanopyStates = new Dictionary<ulong, int>();
            public HashSet<uint> jettisonedShrouds = new HashSet<uint>();
            public Dictionary<ulong, string> jettisonNameRawCache = new Dictionary<ulong, string>();
            public Dictionary<ulong, string[]> parsedJettisonNamesCache = new Dictionary<ulong, string[]>();
            public HashSet<uint> extendedDeployables = new HashSet<uint>();
            /// <summary>S6: pids whose ModuleDeployablePart is currently BROKEN (see FlightRecorder.brokenDeployables).</summary>
            public HashSet<uint> brokenDeployables = new HashSet<uint>();
            /// <summary>S7: pids with a running BaseConverter (see FlightRecorder.activeConverterParts).</summary>
            public HashSet<uint> activeConverterParts = new HashSet<uint>();
            /// <summary>Which converters of those parts run (<see cref="ConverterSet"/>).</summary>
            public Dictionary<uint, int> runningConverters = new Dictionary<uint, int>();
            /// <summary>Pids with a broken ModuleWheelDamage (see FlightRecorder.damagedWheelParts).</summary>
            public HashSet<uint> damagedWheelParts = new HashSet<uint>();
            /// <summary>S4: pids whose KerbalEVA has its jetpack extended.</summary>
            public HashSet<uint> jetpackDeployedParts = new HashSet<uint>();
            /// <summary>S4: pids whose KerbalEVA is ragdolled.</summary>
            public HashSet<uint> ragdollParts = new HashSet<uint>();
            /// <summary>The motion last recorded per kerbal pid (see FlightRecorder.evaMotionTracks).</summary>
            public readonly Dictionary<uint, EvaMotionTrack> evaMotionTracks = new Dictionary<uint, EvaMotionTrack>();
            /// <summary>What each kerbal last wore (see FlightRecorder.kerbalHelmets).</summary>
            public readonly Dictionary<uint, int> kerbalHelmets = new Dictionary<uint, int>();
            /// <summary>The lines and cables this vessel's recording has as hanging (see FlightRecorder.cableRecorder).</summary>
            public readonly CableRecorder cableRecorder = new CableRecorder();
            public HashSet<uint> lightsOn = new HashSet<uint>();
            public HashSet<uint> blinkingLights = new HashSet<uint>();
            public Dictionary<uint, float> lightBlinkRates = new Dictionary<uint, float>();
            public HashSet<uint> deployedGear = new HashSet<uint>();
            public HashSet<uint> openCargoBays = new HashSet<uint>();
            public HashSet<uint> deployedFairings = new HashSet<uint>();
            public HashSet<ulong> deployedLadders = new HashSet<ulong>();
            public HashSet<ulong> deployedAnimationGroups = new HashSet<ulong>();
            public HashSet<ulong> deployedAnimateGenericModules = new HashSet<ulong>();
            public HashSet<ulong> deployedAeroSurfaceModules = new HashSet<ulong>();
            public HashSet<ulong> deployedControlSurfaceModules = new HashSet<ulong>();
            public HashSet<ulong> deployedRobotArmScannerModules = new HashSet<ulong>();
            public HashSet<uint> spinningParts = new HashSet<uint>();
            public Dictionary<ulong, float> modClipLevels = new Dictionary<ulong, float>();
            public Dictionary<ulong, float> modPoseTargets = new Dictionary<ulong, float>();
            public Dictionary<ulong, float> modLamps = new Dictionary<ulong, float>();
            public readonly PartPaintPoll paintPoll = new PartPaintPoll();
            public readonly DeployLimitPoll deployLimitPoll = new DeployLimitPoll();
            public readonly DrainValvePoll drainValvePoll = new DrainValvePoll();
            public Dictionary<ulong, HeatLevel> animateHeatLevels = new Dictionary<ulong, HeatLevel>();
            public readonly PartStateFlickerGate partStateFlicker = new PartStateFlickerGate();

            // Engine/RCS/robotic caches
            public List<(Part part, ModuleEngines engine, int moduleIndex)> cachedEngines;
            public HashSet<ulong> activeEngineKeys = new HashSet<ulong>();
            public HashSet<ulong> allEngineKeys = new HashSet<ulong>(); // all engine modules, active + inactive (#298)
            public Dictionary<ulong, float> lastThrottle = new Dictionary<ulong, float>();
            /// <summary>Armed keys of the settled-throttle rule
            /// (<see cref="FlightRecorder.CheckEngineTransition"/>).</summary>
            public readonly Dictionary<ulong, EngineThrottleStill> engineThrottleStill =
                new Dictionary<ulong, EngineThrottleStill>();
            public HashSet<ulong> loggedEngineModuleKeys = new HashSet<ulong>();
            public List<(Part part, ModuleRCS rcs, int moduleIndex)> cachedRcsModules;
            public HashSet<ulong> activeRcsKeys = new HashSet<ulong>();
            public Dictionary<ulong, float> lastRcsThrottle = new Dictionary<ulong, float>();
            public Dictionary<ulong, int> rcsActiveFrameCount = new Dictionary<ulong, int>();
            public Dictionary<ulong, RcsNozzleMaskState> rcsNozzleStates = new Dictionary<ulong, RcsNozzleMaskState>();
            public HashSet<ulong> loggedRcsModuleKeys = new HashSet<ulong>();
            public List<(Part part, PartModule module, int moduleIndex, string moduleName)> cachedRoboticModules;
            // Null when the vessel carries no module of ModPartModuleTable (every stock install).
            public List<ModPartModuleEntry> cachedModPartModules;
            public HashSet<ulong> activeRoboticKeys = new HashSet<ulong>();
            public Dictionary<ulong, float> lastRoboticPosition = new Dictionary<ulong, float>();
            public Dictionary<ulong, double> lastRoboticSampleUT = new Dictionary<ulong, double>();
            public Dictionary<ulong, FlightRecorder.RoboticMotionWindow> roboticMotionWindows =
                new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
            public HashSet<ulong> loggedRoboticModuleKeys = new HashSet<ulong>();
            public readonly JointTurnState jointTurns = new JointTurnState();
            /// <summary>One-shot log guard for the M5 cached-module ownership guard: a cached
            /// engine / RCS / robotic entry whose part has left this BG vessel is reported once
            /// per key, not once per physics frame.</summary>
            public HashSet<ulong> loggedForeignCachedModuleKeys = new HashSet<ulong>();

            // Environment tracking (TrackSection management)
            public EnvironmentHysteresis environmentHysteresis;
            public TrackSection currentTrackSection;
            public bool trackSectionActive;
            public List<TrackSection> trackSections = new List<TrackSection>();
            public bool isRelativeMode;
            public string currentAnchorRecordingId;
            public RecordingAnchorCandidate currentAnchorCandidate;
            public bool hasCurrentAnchorCandidate;
            // Set by an SOI change while this vessel is loaded (in physics): the next tick
            // samples even if the adaptive sampler would skip it, so the section split at the
            // first sample on the new body lands at the crossing (BackgroundRecorder.PhysicsSoi.cs).
            public bool physicsSoiSamplePending;
            public ProximitySamplingTier debrisProximityTier = ProximitySamplingTier.None;
            public double debrisProximityDistanceMeters = double.NaN;
            public string debrisProximityReason;

            // Phase 7: per-SurfaceMobile-section ground-clearance accumulators
            // (background side mirror of FlightRecorder's foreground state).
            // Reset on `StartBackgroundTrackSection`, populated by the
            // background sampler for Absolute SurfaceMobile/SurfaceStationary
            // sections, and summarised at section close so a `.prec` written
            // from background recording surfaces the same clearance
            // distribution diagnostic as foreground (HR-9 visibility parity).
            // Field names retain the original SurfaceMobile wording.
            public int surfaceMobileSamplesThisSection;
            public double surfaceMobileMinClearanceThisSection = double.NaN;
            public double surfaceMobileMaxClearanceThisSection = double.NaN;
            public double surfaceMobileClearanceSumThisSection;

            // Per-frame rails flags for the current section, index-aligned with
            // currentTrackSection.frames (flag[i] == true means frame i was
            // sampled under rails warp). Used at section close to classify each
            // large gap: a gap touching a rails sample is a structurally-expected
            // jump (Verbose); any other large gap, at 1x or under physics warp, is
            // a dropped-sample signal (WARN). On-rails BG samples never reach the
            // per-frame tick (OnBackgroundPhysicsFrame early-returns on
            // bgVessel.packed). Reset on StartBackgroundTrackSection, trimmed in
            // lockstep with frames in TrimParentAtBranchBoundary.
            public readonly List<bool> sectionFrameWarpFlags = new List<bool>();

            // Sampling silences of a vessel parked past the sampling range
            // (ShouldRestSamplingBeyondRange). The open one starts at the first skipped tick
            // and closes at the first tick that is not skipped, or at a frame committed while
            // it is still parked there (an event-driven snapshot); the closed ones explain the section-close gaps they
            // overlap.
            // Cleared on StartBackgroundTrackSection; a window past a trimmed tail overlaps
            // no gap.
            public double proximitySilenceStartUT = double.NaN;
            public readonly List<FlightRecorder.SamplingSilenceWindow> sectionProximitySilences =
                new List<FlightRecorder.SamplingSilenceWindow>();

            // Part destruction/decoupling tracking
            public HashSet<uint> decoupledPartIds = new HashSet<uint>();

            // Diagnostic guards (prevent log spam, one per module type)
            public HashSet<ulong> loggedLadderClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedAnimationGroupClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedAnimateGenericClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedAeroSurfaceClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedControlSurfaceClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedRobotArmScannerClassificationMisses = new HashSet<ulong>();
            public HashSet<ulong> loggedAnimateHeatClassificationMisses = new HashSet<ulong>();
            public HashSet<uint> loggedCargoBayDeployIndexIssues = new HashSet<uint>();
            public HashSet<uint> loggedCargoBayAnimationIssues = new HashSet<uint>();
            public HashSet<uint> loggedCargoBayClosedPositionIssues = new HashSet<uint>();
            public HashSet<uint> loggedFairingReadFailures = new HashSet<uint>();
        }

        #endregion
    }
}
