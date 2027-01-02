using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.Tests.Generators
{
    public class RecordingBuilder
    {
        private readonly string vesselName;
        private readonly List<ConfigNode> points = new List<ConfigNode>();
        private readonly List<ConfigNode> orbitSegments = new List<ConfigNode>();
        private readonly List<ConfigNode> partEvents = new List<ConfigNode>();
        private readonly List<ConfigNode> flagEvents = new List<ConfigNode>();
        private readonly List<TrackSection> trackSections = new List<TrackSection>();
        private readonly List<SegmentEvent> segmentEvents = new List<SegmentEvent>();
        private List<ControllerInfo> controllers;
        private bool isDebris;
        private string parentAnchorRecordingId;
        private ConfigNode vesselSnapshot;
        private ConfigNode ghostVisualSnapshot;
        private uint spawnedPid;
        private int lastResIdx = -1;
        private string parentRecordingId;
        private string recordedVesselGuid;
        private uint? vesselPersistentIdOverride;
        private string evaCrewName;
        private string recordingId;
        private string chainId;
        private int chainIndex = -1;
        private int chainBranch = -1;
        private bool loopPlayback;
        private double loopIntervalSeconds = 0.0;
        private double loopEndUT = double.NaN;
        private LoopTimeUnit loopTimeUnit = LoopTimeUnit.Sec;
        private uint loopAnchorVesselId;
        private string loopAnchorBodyName;
        private string segmentPhase;
        private string launchSiteName;
        private string startSituation;
        private string segmentBodyName;
        private bool playbackEnabled = true;
        private List<string> recordingGroups = new List<string>();
        private string rewindSaveFileName;
        private double rewindReservedFunds;
        private double rewindReservedScience;
        private float rewindReservedRep;
        private int? terminalState;
        private bool? crewDeathRespawns;
        private bool terminalPredicted;
        private bool terminalRemnantSurvives;
        private bool quietDestroyedEnd;
        private double crewDeathRespawnSeconds = double.NaN;
        private MergeState? mergeState;
        private double terrainHeightAtEnd = double.NaN;
        private OrbitSegment? terminalOrbit;
        private SurfacePosition? terminalPosition;
        private double explicitStartUTOverride = double.NaN;
        private int splitRuleVersion;
        private Dictionary<string, ResourceAmount> startResources;
        private Dictionary<string, ResourceAmount> endResources;
        private RouteRunCargoManifest routeRunManifest;
        private List<RouteHarvestWindow> routeHarvestWindows;
        private List<RouteConnectionWindow> routeConnectionWindows;
        private RouteOriginProof routeOriginProof;
        private List<ToolUse> toolUses;
        private List<DeltaVSnapshot> deltaVSnapshots;
        private List<ScienceDataMove> scienceDataMoves;
        private List<CrewSeating> crewSeatings;
        private List<CrewTakenOut> crewTakenOut;
        private List<ForeignAnchorRecord> foreignAnchors;

        // Default rotation for points that don't specify one explicitly
        private float defaultRotX, defaultRotY, defaultRotZ;
        private float defaultRotW = 1;
        private bool hasDefaultRotation;
        private int formatVersion = RecordingStore.CurrentRecordingFormatVersion;
        private int schemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration;

        public RecordingBuilder(string vesselName)
        {
            this.vesselName = vesselName;
        }

        /// <summary>
        /// Set default rotation for all subsequent AddPoint calls that use
        /// identity rotation (0,0,0,1). Points with explicit non-identity
        /// rotation values are unaffected.
        /// </summary>
        public RecordingBuilder WithDefaultRotation(float x, float y, float z, float w)
        {
            defaultRotX = x;
            defaultRotY = y;
            defaultRotZ = z;
            defaultRotW = w;
            hasDefaultRotation = true;
            return this;
        }

        public RecordingBuilder WithFormatVersion(int version)
        {
            formatVersion = version;
            return this;
        }

        public RecordingBuilder WithSchemaGeneration(int generation)
        {
            schemaGeneration = generation;
            return this;
        }

        public RecordingBuilder WithRecordingId(string id)
        {
            recordingId = id;
            return this;
        }

        public RecordingBuilder AddPoint(double ut, double lat, double lon, double alt,
            string body = "Kerbin",
            float rotX = 0, float rotY = 0, float rotZ = 0, float rotW = 1,
            double funds = 0, float science = 0, float rep = 0)
        {
            // Apply default rotation if caller left rotation at identity (0,0,0,1)
            if (hasDefaultRotation && rotX == 0 && rotY == 0 && rotZ == 0 && rotW == 1)
            {
                rotX = defaultRotX;
                rotY = defaultRotY;
                rotZ = defaultRotZ;
                rotW = defaultRotW;
            }

            var ic = CultureInfo.InvariantCulture;
            var pt = new ConfigNode("POINT");
            pt.AddValue("ut", ut.ToString("R", ic));
            pt.AddValue("lat", lat.ToString("R", ic));
            pt.AddValue("lon", lon.ToString("R", ic));
            pt.AddValue("alt", alt.ToString("R", ic));
            pt.AddValue("rotX", rotX.ToString("R", ic));
            pt.AddValue("rotY", rotY.ToString("R", ic));
            pt.AddValue("rotZ", rotZ.ToString("R", ic));
            pt.AddValue("rotW", rotW.ToString("R", ic));
            pt.AddValue("body", body);
            pt.AddValue("funds", funds.ToString("R", ic));
            pt.AddValue("science", science.ToString("R", ic));
            pt.AddValue("rep", rep.ToString("R", ic));
            points.Add(pt);
            return this;
        }

        /// <summary>
        /// Phase 9 (design doc §12, §17.3.2, §18 Phase 9): adds a synthetic
        /// structural-event snapshot point with the
        /// <see cref="TrajectoryPointFlags.StructuralEventSnapshot"/> bit set on
        /// <see cref="TrajectoryPoint.flags"/>. Mirrors the ConfigNode shape of
        /// <see cref="AddPoint"/> plus a <c>flags</c> value the binary codec
        /// round-trips at v10. Test fixtures using this method must also pin
        /// <see cref="WithFormatVersion"/> to <see cref="RecordingStore.CurrentRecordingFormatVersion"/>
        /// (or rely on the default of <see cref="RecordingStore.CurrentRecordingFormatVersion"/>),
        /// otherwise the v9-or-older binary writer drops the byte.
        /// </summary>
        public RecordingBuilder WithStructuralEventSnapshot(
            double ut, double lat, double lon, double alt,
            string body = "Kerbin",
            float rotX = 0, float rotY = 0, float rotZ = 0, float rotW = 1,
            double funds = 0, float science = 0, float rep = 0)
        {
            // Apply default rotation if caller left rotation at identity (0,0,0,1)
            if (hasDefaultRotation && rotX == 0 && rotY == 0 && rotZ == 0 && rotW == 1)
            {
                rotX = defaultRotX;
                rotY = defaultRotY;
                rotZ = defaultRotZ;
                rotW = defaultRotW;
            }

            var ic = CultureInfo.InvariantCulture;
            var pt = new ConfigNode("POINT");
            pt.AddValue("ut", ut.ToString("R", ic));
            pt.AddValue("lat", lat.ToString("R", ic));
            pt.AddValue("lon", lon.ToString("R", ic));
            pt.AddValue("alt", alt.ToString("R", ic));
            pt.AddValue("rotX", rotX.ToString("R", ic));
            pt.AddValue("rotY", rotY.ToString("R", ic));
            pt.AddValue("rotZ", rotZ.ToString("R", ic));
            pt.AddValue("rotW", rotW.ToString("R", ic));
            pt.AddValue("body", body);
            pt.AddValue("funds", funds.ToString("R", ic));
            pt.AddValue("science", science.ToString("R", ic));
            pt.AddValue("rep", rep.ToString("R", ic));
            // Phase 9: flags byte. ConfigNode-form fixtures don't round-trip
            // through the binary codec — tests asserting on the binary path
            // build TrajectoryPoint directly. The "flags" value is recorded
            // here so any future text-codec extension can pick it up.
            pt.AddValue("flags",
                ((byte)TrajectoryPointFlags.StructuralEventSnapshot).ToString(ic));
            points.Add(pt);
            return this;
        }

        public RecordingBuilder AddOrbitSegment(double startUT, double endUT,
            double inc = 0, double ecc = 0, double sma = 700000,
            double lan = 0, double argPe = 0, double mna = 0, double epoch = 0,
            string body = "Kerbin",
            float ofrX = 0, float ofrY = 0, float ofrZ = 0, float ofrW = 0,
            float avX = 0, float avY = 0, float avZ = 0,
            bool isPredicted = false)
        {
            var ic = CultureInfo.InvariantCulture;
            var seg = new ConfigNode("ORBIT_SEGMENT");
            seg.AddValue("startUT", startUT.ToString("R", ic));
            seg.AddValue("endUT", endUT.ToString("R", ic));
            seg.AddValue("inc", inc.ToString("R", ic));
            seg.AddValue("ecc", ecc.ToString("R", ic));
            seg.AddValue("sma", sma.ToString("R", ic));
            seg.AddValue("lan", lan.ToString("R", ic));
            seg.AddValue("argPe", argPe.ToString("R", ic));
            seg.AddValue("mna", mna.ToString("R", ic));
            seg.AddValue("epoch", epoch.ToString("R", ic));
            seg.AddValue("body", body);
            seg.AddValue("isPredicted", isPredicted ? "True" : "False");
            if (ofrX != 0 || ofrY != 0 || ofrZ != 0 || ofrW != 0)
            {
                seg.AddValue("ofrX", ofrX.ToString("R", ic));
                seg.AddValue("ofrY", ofrY.ToString("R", ic));
                seg.AddValue("ofrZ", ofrZ.ToString("R", ic));
                seg.AddValue("ofrW", ofrW.ToString("R", ic));
            }
            if (avX != 0 || avY != 0 || avZ != 0)
            {
                seg.AddValue("avX", avX.ToString("R", ic));
                seg.AddValue("avY", avY.ToString("R", ic));
                seg.AddValue("avZ", avZ.ToString("R", ic));
            }
            orbitSegments.Add(seg);
            return this;
        }

        public RecordingBuilder WithVesselSnapshot(ConfigNode snapshot)
        {
            vesselSnapshot = snapshot;
            return this;
        }

        public RecordingBuilder WithVesselSnapshot(VesselSnapshotBuilder builder)
        {
            vesselSnapshot = builder.Build();
            return this;
        }

        /// <summary>
        /// Pins <see cref="Recording.VesselPersistentId"/> to a real vessel's pid instead of
        /// the FNV hash of the recording id that <c>ScenarioWriter</c> derives by default. For
        /// a fixture whose recording must name a vessel that already exists in the host save
        /// (the ghost-chain walker keys claims by this pid, and the ghoster despawns the live
        /// vessel that carries it). Opt-in: every existing caller keeps the derived pid.
        /// </summary>
        public RecordingBuilder WithVesselPersistentId(uint pid)
        {
            vesselPersistentIdOverride = pid;
            return this;
        }

        public RecordingBuilder WithSpawnedPid(uint pid)
        {
            spawnedPid = pid;
            return this;
        }

        internal uint GetSpawnedPid() => spawnedPid;

        public RecordingBuilder WithLastResIdx(int idx)
        {
            lastResIdx = idx;
            return this;
        }

        public RecordingBuilder AddPartEvent(double ut, uint pid, int type, string partName = "",
            float value = 0f, int moduleIndex = 0)
        {
            var ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode("PART_EVENT");
            node.AddValue("ut", ut.ToString("R", ic));
            node.AddValue("pid", pid.ToString(ic));
            node.AddValue("type", type.ToString(ic));
            node.AddValue("part", partName);
            node.AddValue("value", value.ToString("R", ic));
            node.AddValue("midx", moduleIndex.ToString(ic));
            partEvents.Add(node);
            return this;
        }

        /// <summary>
        /// A Decoupled event with the recorder's decoupler fire state in its value
        /// (<c>DecoupleFireState</c>): null = unrecorded (older recordings), true = stock fired a
        /// decoupler on the joint, false = the joint broke with no fire (torn off).
        /// </summary>
        public RecordingBuilder AddDecoupledEvent(double ut, uint pid, string partName, bool? fired)
        {
            float value = fired == null ? 0f
                : fired.Value ? DecoupleFire.FiredValue : DecoupleFire.NotFiredValue;
            return AddPartEvent(ut, pid, (int)PartEventType.Decoupled, partName, value);
        }

        public RecordingBuilder AddFlagEvent(double ut, string name, string placedBy,
            string plaqueText, string flagURL, double lat, double lon, double alt,
            float rotX = 0f, float rotY = 0f, float rotZ = 0f, float rotW = 1f,
            string body = "Kerbin")
        {
            var ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode("FLAG_EVENT");
            node.AddValue("ut", ut.ToString("R", ic));
            node.AddValue("name", name ?? "");
            node.AddValue("placedBy", placedBy ?? "");
            node.AddValue("plaqueText", plaqueText ?? "");
            node.AddValue("flagURL", flagURL ?? "");
            node.AddValue("lat", lat.ToString("R", ic));
            node.AddValue("lon", lon.ToString("R", ic));
            node.AddValue("alt", alt.ToString("R", ic));
            node.AddValue("rotX", rotX.ToString("R", ic));
            node.AddValue("rotY", rotY.ToString("R", ic));
            node.AddValue("rotZ", rotZ.ToString("R", ic));
            node.AddValue("rotW", rotW.ToString("R", ic));
            node.AddValue("body", body);
            flagEvents.Add(node);
            return this;
        }

        public RecordingBuilder WithParentRecordingId(string id)
        {
            parentRecordingId = id;
            return this;
        }

        /// <summary>
        /// Sets the launch-identity guid (<see cref="Recording.RecordedVesselGuid"/>).
        /// Opt-in: synthetic recordings leave it null by default, which keeps
        /// <c>QuickloadResumeMatchGuard.LaunchGuidConclusivelyDiffers</c> inconclusive
        /// and preserves the pid-only fallback every existing fixture relies on. A
        /// fixture that also authors a live vessel for the same recording (the RP
        /// quicksave sidecar) should set this to
        /// <c>ScenarioWriter.DeriveVesselLaunchGuid(recordingId)</c> so the two agree.
        /// </summary>
        public RecordingBuilder WithRecordedVesselGuid(string guid)
        {
            recordedVesselGuid = guid;
            return this;
        }

        public RecordingBuilder WithEvaCrewName(string name)
        {
            evaCrewName = name;
            return this;
        }

        public RecordingBuilder WithChainId(string id)
        {
            chainId = id;
            return this;
        }

        public RecordingBuilder WithChainIndex(int index)
        {
            chainIndex = index;
            return this;
        }

        public RecordingBuilder WithChainBranch(int branch)
        {
            chainBranch = branch;
            return this;
        }

        public RecordingBuilder WithLoopPlayback(bool loop = true, double intervalSeconds = 0.0)
        {
            loopPlayback = loop;
            loopIntervalSeconds = intervalSeconds;
            return this;
        }

        /// <summary>Trims the loop to end at <paramref name="endUT"/>, before the recording does.</summary>
        public RecordingBuilder WithLoopEndUT(double endUT)
        {
            loopEndUT = endUT;
            return this;
        }

        public RecordingBuilder WithLoopTimeUnit(LoopTimeUnit unit)
        {
            loopTimeUnit = unit;
            return this;
        }

        /// <summary>
        /// Sets the live-PID loop anchor (<see cref="Recording.LoopAnchorVesselId"/>, written as
        /// <c>loopAnchorPid</c>) and optionally the anchor's body
        /// (<see cref="Recording.LoopAnchorBodyName"/>, <c>loopAnchorBodyName</c>). Production
        /// sets both only at load, from those two keys, so a fixture is the only way to author
        /// a loop-anchored recording. Pass 0 to clear.
        /// </summary>
        public RecordingBuilder WithLoopAnchorVesselId(uint anchorPid, string anchorBodyName = null)
        {
            loopAnchorVesselId = anchorPid;
            loopAnchorBodyName = anchorBodyName;
            return this;
        }

        public RecordingBuilder WithSegmentPhase(string phase)
        {
            segmentPhase = phase;
            return this;
        }

        /// <summary>
        /// Launch identity: what makes a recording LOOPABLE under the
        /// production predicate (Recording.IsLoopableRecording: a named
        /// launch site or a Prelaunch start). Without one of these,
        /// RecordingStore.SanitizeNonLoopableLoopPlayback clears a stamped
        /// LoopPlayback flag at load (a pure orbital coast is deliberately
        /// non-loopable) -- measured on the S1.8 corpus's first flight.
        /// </summary>
        public RecordingBuilder WithLaunchIdentity(string launchSiteName,
            string startSituation = "Prelaunch")
        {
            this.launchSiteName = launchSiteName;
            this.startSituation = startSituation;
            return this;
        }

        public RecordingBuilder WithSegmentBodyName(string body)
        {
            segmentBodyName = body;
            return this;
        }

        public RecordingBuilder WithPlaybackEnabled(bool enabled)
        {
            playbackEnabled = enabled;
            return this;
        }

        public RecordingBuilder WithRecordingGroup(string group)
        {
            if (!recordingGroups.Contains(group))
                recordingGroups.Add(group);
            return this;
        }

        public RecordingBuilder WithRewindSave(string fileName,
            double funds = 0, double science = 0, float rep = 0)
        {
            rewindSaveFileName = fileName;
            rewindReservedFunds = funds;
            rewindReservedScience = science;
            rewindReservedRep = rep;
            return this;
        }

        public RecordingBuilder WithGhostVisualSnapshot(ConfigNode snapshot)
        {
            ghostVisualSnapshot = snapshot;
            return this;
        }

        public RecordingBuilder WithGhostVisualSnapshot(VesselSnapshotBuilder builder)
        {
            ghostVisualSnapshot = builder.Build();
            return this;
        }

        public RecordingBuilder WithTerminalState(int terminalState)
        {
            this.terminalState = terminalState;
            return this;
        }

        /// <summary>
        /// A Destroyed ending Parsek only predicted (Recording.TerminalPredicted; key
        /// terminalPredicted): its crew die with it like a confirmed crash (owner ruling Q6c).
        /// </summary>
        public RecordingBuilder WithPredictedDestroyedTerminal()
        {
            terminalState = (int)TerminalState.Destroyed;
            terminalPredicted = true;
            return this;
        }

        /// <summary>
        /// A Destroyed ending sealed over a remnant KSP still keeps (an identity loss;
        /// Recording.TerminalRemnantSurvives, key terminalRemnantSurvives): its crew are decided
        /// per part (owner ruling Q6b).
        /// </summary>
        public RecordingBuilder WithRemnantSurvivesDestroyedTerminal()
        {
            terminalState = (int)TerminalState.Destroyed;
            terminalPredicted = true;
            terminalRemnantSurvives = true;
            return this;
        }

        /// <summary>
        /// A Destroyed ending stock decided for a chuted craft it deleted out of range
        /// (Recording.QuietDestroyedEnd; key quietEnd): the ghost comes down under its chutes
        /// and ends with no explosion.
        /// </summary>
        public RecordingBuilder WithQuietDestroyedEnd()
        {
            terminalState = (int)TerminalState.Destroyed;
            quietDestroyedEnd = true;
            return this;
        }

        /// <summary>
        /// Stamps the crew death respawn policy (Recording.CrewDeathRespawns /
        /// CrewDeathRespawnSeconds; keys crewDeathRespawn / crewDeathRespawnSec) the way
        /// KerbalsModule.PopulateCrewEndStates stamps it at a recorded death.
        /// </summary>
        public RecordingBuilder WithCrewDeathRespawn(bool respawns, double timerSeconds)
        {
            crewDeathRespawns = respawns;
            crewDeathRespawnSeconds = timerSeconds;
            return this;
        }

        public RecordingBuilder WithTerrainHeightAtEnd(double height)
        {
            terrainHeightAtEnd = height;
            return this;
        }

        /// <summary>
        /// Stamps the recorded terminal surface position (<c>Recording.TerminalPosition</c>,
        /// the <c>TERMINAL_POSITION</c> node a live Landed / Splashed commit writes), which the
        /// <c>LeafVesselPlacement</c> in-game cell compares a spawned vessel against. Carried by
        /// the tree path only (<c>ScenarioWriter.BuildRecording</c>). The rotation is left
        /// unrecorded (<c>rotationRecorded = False</c>).
        /// </summary>
        public RecordingBuilder WithTerminalPosition(string body, double lat, double lon,
            double alt, bool splashed = false)
        {
            terminalPosition = new SurfacePosition
            {
                body = body,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                rotationRecorded = false,
                situation = splashed ? SurfaceSituation.Splashed : SurfaceSituation.Landed,
            };
            return this;
        }

        /// <summary>The real ships that stood at the ship when its flight ended
        /// (<see cref="SurfacePosition.standingShips"/>). After <see cref="WithTerminalPosition"/>.</summary>
        internal RecordingBuilder WithShipsAtEnd(params StandingShipNote[] notes)
        {
            SurfacePosition end = terminalPosition.Value;
            end.standingShips = new List<StandingShipNote>(notes);
            terminalPosition = end;
            return this;
        }

        /// <summary>
        /// Stamps the recorded terminal orbit (<c>Recording.TerminalOrbit*</c>), which an
        /// Orbiting-terminal spawn propagates to the current UT instead of spawning at the
        /// last trajectory point (<c>VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState</c>).
        /// Carried by the tree path only (<c>ScenarioWriter.BuildRecording</c>); angles are
        /// KSP-native degrees, <paramref name="mna"/> radians, like an <c>ORBIT</c> node.
        /// </summary>
        public RecordingBuilder WithTerminalOrbit(string body, double sma, double ecc,
            double inc, double lan, double argPe, double mna, double epoch)
        {
            terminalOrbit = new OrbitSegment
            {
                bodyName = body,
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = inc,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = mna,
                epoch = epoch,
            };
            return this;
        }

        /// <summary>
        /// OPT-IN <see cref="Recording.MergeState"/> authoring (R7-FIXTURE-GAPS
        /// gap 2). Unset leaves the recording at <see cref="Recording"/>'s own
        /// default (<see cref="MergeState.Immutable"/>), which is also what the
        /// production codec reads back when the <c>mergeState</c> key is absent -
        /// so an existing fixture that never calls this is byte-identical.
        /// <para>
        /// Set it to <see cref="MergeState.CommittedProvisional"/> to author an
        /// OPEN rewind slot: <c>UnfinishedFlightClassifier.IsSlotEffectiveTipOpen</c>
        /// reads the slot's effective tip MergeState and admits ONLY
        /// CommittedProvisional, so an Immutable tip is a CLOSED (sealed) slot and
        /// <see cref="EffectiveState.IsUnfinishedFlight"/> returns false for every
        /// recording mapped to it. Authoring the key is what lets an injected
        /// corpus surface an Unfinished Flight at all.
        /// </para>
        /// <para>
        /// Serialization is the production one: <c>ScenarioWriter.BuildRecording</c>
        /// stamps the field on the <see cref="Recording"/> and
        /// <c>RecordingTreeRecordCodec.SaveRewindToStagingMergeState</c> writes
        /// <c>mergeState = &lt;enum name&gt;</c> (omitted when Immutable). There is
        /// deliberately no hand-written key here - mirroring the codec by hand is
        /// how a fixture drifts from the format it claims to produce.
        /// </para>
        /// </summary>
        public RecordingBuilder WithMergeState(MergeState state)
        {
            mergeState = state;
            return this;
        }

        internal RecordingBuilder WithStartResources(Dictionary<string, ResourceAmount> resources)
        {
            startResources = resources;
            return this;
        }

        internal RecordingBuilder WithEndResources(Dictionary<string, ResourceAmount> resources)
        {
            endResources = resources;
            return this;
        }

        /// <summary>
        /// M2 full-run cargo manifest (plan D3). Pass <c>endCaptured: false</c>
        /// with a null <paramref name="endTransportResources"/> for a start-only
        /// (ForceStop-shaped) manifest. Serialized via the
        /// <c>RouteProofCodec</c> chokepoint in <see cref="BuildV3Metadata"/>.
        /// </summary>
        internal RecordingBuilder WithRouteRunManifest(
            List<uint> transportPartPersistentIds,
            Dictionary<string, ResourceAmount> startTransportResources,
            Dictionary<string, ResourceAmount> endTransportResources,
            bool endCaptured)
        {
            routeRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = transportPartPersistentIds,
                StartTransportResources = startTransportResources,
                EndTransportResources = endTransportResources,
                EndCaptured = endCaptured
            };
            return this;
        }

        /// <summary>Returns the run cargo manifest (may be null).</summary>
        internal RouteRunCargoManifest GetRouteRunManifest() => routeRunManifest;

        /// <summary>
        /// M2 harvest window (plan D4). Call once per window; an open window
        /// uses <c>endUT: double.NaN</c> with a null end manifest.
        /// </summary>
        internal RecordingBuilder WithHarvestWindow(
            double startUT,
            double endUT,
            Dictionary<string, ResourceAmount> startTransportResources,
            Dictionary<string, ResourceAmount> endTransportResources,
            bool openedAtRecordingStart = false,
            bool closedAtRecordingStop = false,
            string bodyName = null,
            double latitude = 0.0,
            double longitude = 0.0,
            double altitude = 0.0,
            int situationAtOpen = -1,
            List<string> activeConverters = null)
        {
            if (routeHarvestWindows == null)
                routeHarvestWindows = new List<RouteHarvestWindow>();
            routeHarvestWindows.Add(new RouteHarvestWindow
            {
                WindowId = "harvest-" + startUT.ToString("R", CultureInfo.InvariantCulture),
                StartUT = startUT,
                EndUT = endUT,
                OpenedAtRecordingStart = openedAtRecordingStart,
                ClosedAtRecordingStop = closedAtRecordingStop,
                StartTransportResources = startTransportResources,
                EndTransportResources = endTransportResources,
                BodyName = bodyName,
                Latitude = latitude,
                Longitude = longitude,
                Altitude = altitude,
                SituationAtOpen = situationAtOpen,
                ActiveConverters = activeConverters
            });
            return this;
        }

        /// <summary>Returns the harvest window list (may be null).</summary>
        internal List<RouteHarvestWindow> GetRouteHarvestWindows() => routeHarvestWindows;

        /// <summary>
        /// Appends one witnessed dock-transfer-undock
        /// <see cref="RouteConnectionWindow"/> — the payload
        /// <c>RouteAnalysisEngine</c> reads to decide route eligibility. Call
        /// once per window; multiple calls append in call order (the engine
        /// sorts by <c>DockUT</c> itself, so authoring order is free). A null
        /// window is ignored.
        /// <para>
        /// Serialization is the production one: the window is stamped onto a
        /// <see cref="Recording"/> proof carrier in
        /// <see cref="SerializeRouteProofMetadataInto"/> and written through
        /// <c>RouteProofCodec.SerializeRouteProofMetadata</c> -&gt;
        /// <c>RouteProofCodec</c>, the same chokepoint the production recording
        /// writer (<c>RecordingTreeRecordCodec.SaveRecordingResourceAndState</c>)
        /// uses. There is
        /// deliberately no hand-written <c>ROUTE_CONNECTION_WINDOWS</c> node
        /// here — mirroring the codec by hand is how a fixture drifts from the
        /// format it claims to produce.
        /// </para>
        /// <para>
        /// See <see cref="RouteWindowFixtures"/> for a ready-made
        /// production-shaped LANDED-endpoint delivery window.
        /// </para>
        /// </summary>
        internal RecordingBuilder WithRouteConnectionWindow(RouteConnectionWindow window)
        {
            if (window == null)
                return this;
            if (routeConnectionWindows == null)
                routeConnectionWindows = new List<RouteConnectionWindow>();
            routeConnectionWindows.Add(window);
            return this;
        }

        /// <summary>
        /// Sets the start-docked <see cref="RouteOriginProof"/> (the depot
        /// partner a run undocked from at recording start, plus its M1 origin
        /// endpoint descriptor and the transport's start/end cargo). One per
        /// recording — a second call replaces the first, matching the field's
        /// single-valued shape on <see cref="Recording"/>. Serialized through
        /// the same <c>RouteProofCodec</c> chokepoint as
        /// <see cref="WithRouteConnectionWindow"/>.
        /// <para>
        /// A KSC-launched run leaves this null: its origin is proven by
        /// <see cref="WithLaunchIdentity"/> + a Kerbin <c>StartBodyName</c>
        /// instead (<c>RouteAnalysisEngine.IsKscOriginRecording</c>).
        /// </para>
        /// </summary>
        internal RecordingBuilder WithRouteOriginProof(RouteOriginProof proof)
        {
            routeOriginProof = proof;
            return this;
        }

        /// <summary>
        /// Appends one tool use (A3): <paramref name="kind"/> first used at
        /// <paramref name="firstUT"/>, with an optional <paramref name="detail"/>. Multiple calls
        /// append in call order. Serialized through the production <c>ToolUseFacts.SaveInto</c>
        /// chokepoint, so a fixture node carries the codec's own <c>TOOL_USE</c> shape; a
        /// builder that never calls this writes no <c>TOOL_USE</c> child.
        /// </summary>
        internal RecordingBuilder WithToolUse(ToolKind kind, string detail, double firstUT)
        {
            if (toolUses == null)
                toolUses = new List<ToolUse>();
            toolUses.Add(new ToolUse { Kind = kind, Detail = detail, FirstUT = firstUT });
            return this;
        }

        /// <summary>Returns the tool uses (may be null).</summary>
        internal List<ToolUse> GetToolUses() => toolUses;

        /// <summary>
        /// Adds one delta-v snapshot (design-mission-profile.md section 8.1), kept in UT
        /// order. Written through the production <c>DeltaVSnapshotCodec</c> by
        /// <see cref="Build"/> and <see cref="BuildV3Metadata"/>; a builder with none writes
        /// no <c>DELTAV</c> node.
        /// </summary>
        internal RecordingBuilder AddDeltaVSnapshot(DeltaVSnapshot snapshot)
        {
            DeltaVSnapshotList.TryInsertByUT(ref deltaVSnapshots, snapshot, int.MaxValue);
            return this;
        }

        /// <summary>
        /// Adds an Ok snapshot with one stage holding the whole vacuum total.
        /// </summary>
        internal RecordingBuilder AddDeltaVSnapshot(
            double ut, DeltaVTrigger trigger, double vacuum, double seaLevel = double.NaN,
            double actual = double.NaN, int stage = 0, double burnTimeSeconds = 0.0)
        {
            return AddDeltaVSnapshot(new DeltaVSnapshot(
                ut, trigger, DeltaVSnapshotStatus.Ok, vacuum,
                double.IsNaN(seaLevel) ? vacuum : seaLevel,
                double.IsNaN(actual) ? vacuum : actual,
                new[] { new DeltaVStageReading(stage, vacuum, burnTimeSeconds) }));
        }

        /// <summary>Returns the delta-v snapshots (may be null).</summary>
        internal List<DeltaVSnapshot> GetDeltaVSnapshots() => deltaVSnapshots;

        /// <summary>
        /// Adds one science data move (one end of a move, the science data tracker), kept in
        /// UT order. Written through the production <c>ScienceDataMoveCodec</c> by
        /// <see cref="Build"/> and <see cref="BuildV3Metadata"/>; a builder with none writes no
        /// <c>SCIENCE_DATA</c> node.
        /// </summary>
        internal RecordingBuilder AddScienceDataMove(ScienceDataMove move)
        {
            ScienceDataMoveList.TryInsertByUT(ref scienceDataMoves, move, int.MaxValue);
            return this;
        }

        /// <summary>Adds one move of a part-held subject.</summary>
        internal RecordingBuilder AddScienceDataMove(double ut, ScienceDataMoveSide side,
            ScienceDataMoveCause cause, string subjectId, string partName, uint partPid = 100000,
            string counterpartPartName = null, string holderKerbal = null, string counterpartKerbal = null)
        {
            return AddScienceDataMove(new ScienceDataMove
            {
                UT = ut, Side = side, Cause = cause, SubjectId = subjectId, PartName = partName,
                PartPersistentId = partPid, ModuleIndex = 0, HolderKerbal = holderKerbal,
                CounterpartPartName = counterpartPartName, CounterpartKerbal = counterpartKerbal,
            });
        }

        /// <summary>Returns the science data moves (may be null).</summary>
        internal List<ScienceDataMove> GetScienceDataMoves() => scienceDataMoves;

        /// <summary>Notes who sits where from <paramref name="ut"/> on; a builder with none writes no
        /// <c>CREW_SEATS</c> node.</summary>
        internal RecordingBuilder AddCrewSeating(double ut, params CabinSeat[] seats)
        {
            CrewSeatingList.Record(ref crewSeatings, ut, new List<CabinSeat>(seats));
            return this;
        }

        internal List<CrewSeating> GetCrewSeatings() => crewSeatings;

        /// <summary>Notes a kerbal a crew mod took out of the ship alive; a builder with none writes no
        /// <c>CREW_TAKEN_OUT</c> node.</summary>
        internal RecordingBuilder AddCrewTakenOut(double ut, string kerbal, string standIn = null)
        {
            CrewTakenOutList.Add(ref crewTakenOut, new CrewTakenOut { UT = ut, Kerbal = kerbal, StandIn = standIn });
            return this;
        }

        internal List<CrewTakenOut> GetCrewTakenOut() => crewTakenOut;

        /// <summary>
        /// Adds a FOREIGN_ANCHOR entry (a live vessel outside the tree the recorder anchored a
        /// pid-only Relative section to), written through the production codec.
        /// </summary>
        internal RecordingBuilder WithForeignAnchor(uint pid, string guid, string name, double firstUT)
        {
            ForeignAnchorList.AddOrKeep(ref foreignAnchors, pid, guid, name, firstUT);
            return this;
        }

        /// <summary>Returns the foreign anchors (may be null).</summary>
        internal List<ForeignAnchorRecord> GetForeignAnchors() => foreignAnchors;

        /// <summary>Returns the connection window list (may be null).</summary>
        internal List<RouteConnectionWindow> GetRouteConnectionWindows() => routeConnectionWindows;

        /// <summary>Returns the start-docked origin proof (may be null).</summary>
        internal RouteOriginProof GetRouteOriginProof() => routeOriginProof;

        // --- v6 TrackSection builder methods ---

        /// <summary>
        /// Adds a TrackSection with full control over all parameters.
        /// </summary>
        public RecordingBuilder AddTrackSection(
            SegmentEnvironment env, ReferenceFrame refFrame, TrackSectionSource source,
            double startUT, double endUT,
            List<TrajectoryPoint> frames = null, List<OrbitSegment> checkpoints = null,
            uint anchorVesselId = 0, float sampleRateHz = 0f,
            string anchorRecordingId = null,
            bool isBoundarySeam = false)
        {
            var section = new TrackSection
            {
                environment = env,
                referenceFrame = refFrame,
                source = source,
                startUT = startUT,
                endUT = endUT,
                frames = frames ?? new List<TrajectoryPoint>(),
                checkpoints = checkpoints ?? new List<OrbitSegment>(),
                anchorVesselId = anchorVesselId,
                anchorRecordingId = anchorRecordingId,
                sampleRateHz = sampleRateHz,
                isBoundarySeam = isBoundarySeam
            };
            trackSections.Add(section);
            return this;
        }

        /// <summary>
        /// Adds a fully-specified TrackSection, copying nested lists so fixtures can safely
        /// reuse shared boundary points and metadata without leaking mutable references.
        /// </summary>
        public RecordingBuilder AddTrackSection(TrackSection section)
        {
            var copy = section;
            copy.frames = section.frames != null
                ? new List<TrajectoryPoint>(section.frames)
                : new List<TrajectoryPoint>();
            copy.checkpoints = section.checkpoints != null
                ? new List<OrbitSegment>(section.checkpoints)
                : new List<OrbitSegment>();
            trackSections.Add(copy);
            return this;
        }

        /// <summary>
        /// Convenience: creates an ATMOSPHERIC + ABSOLUTE + Active section with no frames.
        /// Frames can be added separately or the section can serve as a time-range marker.
        /// </summary>
        public RecordingBuilder AddAtmosphericSection(double startUT, double endUT)
        {
            return AddTrackSection(
                SegmentEnvironment.Atmospheric, ReferenceFrame.Absolute, TrackSectionSource.Active,
                startUT, endUT, sampleRateHz: 10.0f);
        }

        /// <summary>
        /// Convenience: creates an EXO_BALLISTIC + ORBITAL_CHECKPOINT + Checkpoint section
        /// with a single orbital checkpoint.
        /// </summary>
        public RecordingBuilder AddOrbitalCheckpointSection(double startUT, double endUT, OrbitSegment checkpoint)
        {
            return AddTrackSection(
                SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint, TrackSectionSource.Checkpoint,
                startUT, endUT,
                checkpoints: new List<OrbitSegment> { checkpoint },
                sampleRateHz: 0.1f);
        }

        // --- v6 SegmentEvent builder methods ---

        /// <summary>
        /// Adds a SegmentEvent with explicit type, UT, and optional details.
        /// </summary>
        public RecordingBuilder AddSegmentEvent(SegmentEventType type, double ut, string details = null)
        {
            segmentEvents.Add(new SegmentEvent
            {
                type = type,
                ut = ut,
                details = details
            });
            return this;
        }

        /// <summary>
        /// Convenience: adds a ControllerChange segment event.
        /// </summary>
        public RecordingBuilder AddControllerChangeEvent(double ut, string details)
        {
            return AddSegmentEvent(SegmentEventType.ControllerChange, ut, details);
        }

        /// <summary>
        /// Convenience: adds a PartDestroyed segment event with part name and PID in details.
        /// </summary>
        public RecordingBuilder AddPartDestroyedEvent(double ut, string partName, uint partPid)
        {
            return AddSegmentEvent(SegmentEventType.PartDestroyed, ut,
                $"{partName}:{partPid}");
        }

        // --- v6 ControllerInfo builder methods ---

        /// <summary>
        /// Sets the full list of controllers from the given array.
        /// </summary>
        public RecordingBuilder WithControllers(params ControllerInfo[] ctrls)
        {
            controllers = new List<ControllerInfo>(ctrls);
            return this;
        }

        /// <summary>
        /// Adds a single controller to the controllers list.
        /// </summary>
        public RecordingBuilder AddController(string type, string partName, uint partPid)
        {
            if (controllers == null)
                controllers = new List<ControllerInfo>();
            controllers.Add(new ControllerInfo
            {
                type = type,
                partName = partName,
                partPersistentId = partPid
            });
            return this;
        }

        /// <summary>
        /// Shapes this recording as an EVA-placed ground part's tree member (design:
        /// docs/parsek-flight-recorder-design.md section 4.11): an
        /// <c>InventoryPartPlaced</c> event at <paramref name="placedUT"/> keyed by the
        /// placed part's own pid, and, when <paramref name="pickedUpUT"/> is given, ONE
        /// <c>InventoryPartRemoved</c> event there plus the <c>Disassembled</c> terminal
        /// the pick-up stamps. Pair it with a single-part snapshot, whose part pid is
        /// <c>100000</c> (<see cref="VesselSnapshotBuilder"/>), and wire the tree with
        /// <see cref="ScenarioWriter.GroundPartPlacedBranch"/>.
        /// </summary>
        public RecordingBuilder AsPlacedGroundPart(
            uint partPid, string partName, double placedUT, double? pickedUpUT = null)
        {
            AddPartEvent(placedUT, partPid, (int)PartEventType.InventoryPartPlaced, partName);
            if (pickedUpUT.HasValue)
            {
                AddPartEvent(pickedUpUT.Value, partPid, (int)PartEventType.InventoryPartRemoved, partName);
                terminalState = (int)TerminalState.Disassembled;
            }
            isDebris = false;
            return this;
        }

        /// <summary>
        /// Shapes this recording as a foreign vessel that joined an EVA kerbal's tree when the
        /// kerbal moved a stored part into or out of one of its containers (design:
        /// docs/parsek-flight-recorder-design.md section 4.12): one transfer SegmentEvent at
        /// <paramref name="transferUT"/>, built by the production helper so the details
        /// string is the one the recorder writes. Wire the tree with
        /// <see cref="ScenarioWriter.InventoryTransferBranch"/>.
        /// </summary>
        public RecordingBuilder AsForeignCargoPartner(
            double transferUT, SegmentEventType direction, string partName,
            int slot = 0, uint containerPartPid = 100000u)
        {
            int quantityAfter = direction == SegmentEventType.PartRemoved ? 0 : 1;
            SegmentEvent e = ForeignInventoryTransfer.BuildTransferSegmentEvent(
                transferUT, direction, partName, slot, quantityAfter, containerPartPid);
            AddSegmentEvent(e.type, e.ut, e.details);
            isDebris = false;
            return this;
        }

        /// <summary>
        /// Marks this recording as debris (vessel has no controller parts).
        /// </summary>
        public RecordingBuilder AsDebris()
        {
            isDebris = true;
            return this;
        }

        /// <summary>
        /// Sets the v13 debris parent-anchor contract: <see cref="Recording.ParentAnchorRecordingId"/>
        /// is stamped to <paramref name="parentRecordingId"/> on serialization. The caller
        /// must also call <see cref="AsDebris"/> — the field is sparsely written and only
        /// emitted to the ConfigNode when <c>isDebris == true &amp;&amp; parentRecordingId != null</c>,
        /// matching the recorder's <c>Recording.ApplyParentAnchorContract</c> contract.
        /// </summary>
        public RecordingBuilder WithParentAnchorRecordingId(string parentRecordingId)
        {
            parentAnchorRecordingId = parentRecordingId;
            return this;
        }

        /// <summary>
        /// Returns the track sections list (for test assertions).
        /// </summary>
        public List<TrackSection> GetTrackSections() => trackSections;

        /// <summary>
        /// Returns the segment events list (for test assertions).
        /// </summary>
        public List<SegmentEvent> GetSegmentEvents() => segmentEvents;

        /// <summary>
        /// Returns the recording ID (auto-generates one if not set).
        /// </summary>
        public string GetRecordingId()
        {
            if (string.IsNullOrEmpty(recordingId))
                recordingId = System.Guid.NewGuid().ToString("N");
            return recordingId;
        }

        /// <summary>
        /// Builds the trajectory data as a PARSEK_RECORDING ConfigNode for .prec files.
        /// </summary>
        public ConfigNode BuildTrajectoryNode()
        {
            var node = new ConfigNode("PARSEK_RECORDING");
            node.AddValue("version", formatVersion.ToString(CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", schemaGeneration.ToString(CultureInfo.InvariantCulture));
            node.AddValue("recordingId", GetRecordingId());
            if (trackSections.Count > 0)
            {
                bool sectionAuthoritative = TrajectoryTextSidecarCodec.HasCompleteTrackSectionPayloadForFlatSync(
                    trackSections, allowRelativeSections: true);
                node.AddValue("sectionAuthoritative", sectionAuthoritative ? "True" : "False");
            }

            foreach (var pt in points)
                node.AddNode(pt);
            foreach (var seg in orbitSegments)
                node.AddNode(seg);
            foreach (var pe in partEvents)
                node.AddNode(pe);
            foreach (var fe in flagEvents)
                node.AddNode(fe);

            // v6: serialize segment events and track sections
            if (segmentEvents.Count > 0)
                TrajectoryTextSidecarCodec.SerializeSegmentEvents(new ConfigNodeTrajectorySink(node), segmentEvents);
            if (trackSections.Count > 0)
                TrajectoryTextSidecarCodec.SerializeTrackSections(new ConfigNodeTrajectorySink(node), trackSections);

            return node;
        }

        /// <summary>
        /// Builds a v3 metadata-only RECORDING node (no inline POINT/snapshot data).
        /// </summary>
        public ConfigNode BuildV3Metadata()
        {
            var node = new ConfigNode("RECORDING");
            node.AddValue("vesselName", vesselName);
            node.AddValue("pointCount", points.Count);
            node.AddValue("recordingId", GetRecordingId());
            node.AddValue("recordingFormatVersion", formatVersion.ToString(CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", schemaGeneration.ToString(CultureInfo.InvariantCulture));
            var snapshotModeRecording = new Recording
            {
                VesselSnapshot = vesselSnapshot,
                GhostVisualSnapshot = ghostVisualSnapshot ?? vesselSnapshot
            };
            GhostSnapshotMode ghostSnapshotMode = RecordingSidecarStore.DetermineGhostSnapshotMode(snapshotModeRecording);
            if (ghostSnapshotMode != GhostSnapshotMode.Unspecified)
                node.AddValue("ghostSnapshotMode", ghostSnapshotMode.ToString());
            node.AddValue("loopPlayback", loopPlayback.ToString());
            if (!string.IsNullOrEmpty(launchSiteName))
                node.AddValue("launchSiteName", launchSiteName);
            if (!string.IsNullOrEmpty(startSituation))
                node.AddValue("startSituation", startSituation);
            node.AddValue("loopIntervalSeconds", GetLoopIntervalSeconds().ToString("R", CultureInfo.InvariantCulture));
            if (!double.IsNaN(loopEndUT))
                node.AddValue("loopEndUT", loopEndUT.ToString("R", CultureInfo.InvariantCulture));
            if (loopTimeUnit != LoopTimeUnit.Sec)
                node.AddValue("loopTimeUnit", loopTimeUnit.ToString());
            if (loopAnchorVesselId != 0)
                node.AddValue("loopAnchorPid", loopAnchorVesselId.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(loopAnchorBodyName))
                node.AddValue("loopAnchorBodyName", loopAnchorBodyName);

            if (!string.IsNullOrEmpty(parentRecordingId))
                node.AddValue("parentRecordingId", parentRecordingId);
            if (!string.IsNullOrEmpty(evaCrewName))
                node.AddValue("evaCrewName", evaCrewName);

            if (!string.IsNullOrEmpty(chainId))
                node.AddValue("chainId", chainId);
            if (chainIndex >= 0)
                node.AddValue("chainIndex", chainIndex);
            if (chainBranch > 0)
                node.AddValue("chainBranch", chainBranch);

            if (spawnedPid != 0)
                node.AddValue("spawnedPid", spawnedPid);

            node.AddValue("lastResIdx", lastResIdx);

            // UI grouping tags (multi-group membership)
            for (int g = 0; g < recordingGroups.Count; g++)
                node.AddValue("recordingGroup", recordingGroups[g]);
            if (!string.IsNullOrEmpty(segmentPhase))
                node.AddValue("segmentPhase", segmentPhase);
            if (!string.IsNullOrEmpty(segmentBodyName))
                node.AddValue("segmentBodyName", segmentBodyName);
            if (!playbackEnabled)
                node.AddValue("playbackEnabled", playbackEnabled.ToString());

            if (!string.IsNullOrEmpty(rewindSaveFileName))
            {
                var ic2 = CultureInfo.InvariantCulture;
                node.AddValue("rewindSave", rewindSaveFileName);
                node.AddValue("rewindResFunds", rewindReservedFunds.ToString("R", ic2));
                node.AddValue("rewindResSci", rewindReservedScience.ToString("R", ic2));
                node.AddValue("rewindResRep", rewindReservedRep.ToString("R", ic2));
            }

            if (terminalState.HasValue)
                node.AddValue("terminalState", terminalState.Value.ToString(CultureInfo.InvariantCulture));
            if (terminalPredicted)
                node.AddValue("terminalPredicted", "True");
            if (terminalRemnantSurvives)
                node.AddValue("terminalRemnantSurvives", "True");
            if (quietDestroyedEnd)
                node.AddValue("quietEnd", "True");
            if (crewDeathRespawns.HasValue)
            {
                node.AddValue("crewDeathRespawn", crewDeathRespawns.Value.ToString());
                if (!double.IsNaN(crewDeathRespawnSeconds))
                    node.AddValue("crewDeathRespawnSec", crewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture));
            }

            if (!double.IsNaN(terrainHeightAtEnd))
                node.AddValue("terrainHeightAtEnd", terrainHeightAtEnd.ToString("R", CultureInfo.InvariantCulture));

            // v6: Controller info
            if (controllers != null)
            {
                var ic2 = CultureInfo.InvariantCulture;
                for (int i = 0; i < controllers.Count; i++)
                {
                    ConfigNode ctrlNode = node.AddNode("CONTROLLER");
                    ctrlNode.AddValue("type", controllers[i].type ?? "");
                    ctrlNode.AddValue("part", controllers[i].partName ?? "");
                    ctrlNode.AddValue("pid", controllers[i].partPersistentId.ToString(ic2));
                }
            }

            // v6: IsDebris
            if (isDebris)
                node.AddValue("isDebris", isDebris.ToString());

            // v12: ParentAnchorRecordingId — sparse, only emitted when debris AND
            // an anchor parent id is set. Mirrors RecordingTreeRecordCodec.SaveRecordingInto's
            // "only when non-null" rule so non-debris recordings stay byte-identical.
            if (isDebris && !string.IsNullOrEmpty(parentAnchorRecordingId))
                node.AddValue("parentAnchorRecordingId", parentAnchorRecordingId);

            // Resource manifests (Phase 11)
            SerializeResourceManifestInto(node);

            // M2 route-proof metadata (sparse): routes through the same
            // RouteProofCodec chokepoint both persistence paths use, so test
            // fixtures exercise the production node shape.
            SerializeRouteProofMetadataInto(node);

            // A3 tool uses (sparse, production codec)
            SerializeToolUsesInto(node);

            // Delta-v snapshots (sparse, through the production codec)
            DeltaVSnapshotCodec.Serialize(node, deltaVSnapshots);

            // Science data moves (sparse, through the production codec)
            ScienceDataMoveCodec.Serialize(node, scienceDataMoves);
            CrewSeatingCodec.Serialize(node, crewSeatings);
            CrewTakenOutCodec.Serialize(node, crewTakenOut);

            // Foreign anchors (sparse, through the production codec)
            ForeignAnchorList.Serialize(node, foreignAnchors);

            return node;
        }

        /// <summary>Returns the start resources dictionary (may be null).</summary>
        internal Dictionary<string, ResourceAmount> GetStartResources() => startResources;

        /// <summary>Returns the end resources dictionary (may be null).</summary>
        internal Dictionary<string, ResourceAmount> GetEndResources() => endResources;

        /// <summary>
        /// Serializes StartResources/EndResources into a RESOURCE_MANIFEST node on parent,
        /// matching the format used by RecordingManifestCodec.SerializeResourceManifest.
        /// </summary>
        private void SerializeResourceManifestInto(ConfigNode parent)
        {
            bool hasStart = startResources != null && startResources.Count > 0;
            bool hasEnd = endResources != null && endResources.Count > 0;
            if (!hasStart && !hasEnd)
                return;

            var ic = CultureInfo.InvariantCulture;
            ConfigNode manifestNode = parent.AddNode("RESOURCE_MANIFEST");

            var keys = new HashSet<string>();
            if (hasStart)
                foreach (var k in startResources.Keys) keys.Add(k);
            if (hasEnd)
                foreach (var k in endResources.Keys) keys.Add(k);

            foreach (var name in keys)
            {
                ConfigNode resNode = manifestNode.AddNode("RESOURCE");
                resNode.AddValue("name", name);

                if (hasStart && startResources.TryGetValue(name, out var startRa))
                {
                    resNode.AddValue("startAmount", startRa.amount.ToString("R", ic));
                    resNode.AddValue("startMax", startRa.maxAmount.ToString("R", ic));
                }

                if (hasEnd && endResources.TryGetValue(name, out var endRa))
                {
                    resNode.AddValue("endAmount", endRa.amount.ToString("R", ic));
                    resNode.AddValue("endMax", endRa.maxAmount.ToString("R", ic));
                }
            }
        }

        /// <summary>Returns the vessel name.</summary>
        public string GetVesselName() => vesselName;

        /// <summary>Returns the number of flat points the builder holds.</summary>
        public int GetPointCount() => points.Count;

        /// <summary>Returns the UT of the first point, or 0 if no points.</summary>
        /// <summary>
        /// Sets the recording's <c>ExplicitStartUT</c> to <paramref name="ut"/> instead of its
        /// first point's UT. A placed ground part keeps its start at the placement while its
        /// first sample can come later (todo PLACED-PART-GHOST-LATE-START): the recording then
        /// starts before its first playable sample. Only an EARLIER value widens the start
        /// (<see cref="Recording.StartUT"/>).
        /// </summary>
        public RecordingBuilder WithExplicitStartUT(double ut)
        {
            explicitStartUTOverride = ut;
            return this;
        }

        /// <summary>The <see cref="WithExplicitStartUT"/> override, NaN when unset.</summary>
        public double GetExplicitStartUTOverride() => explicitStartUTOverride;

        /// <summary>
        /// Stamps <see cref="Recording.SplitRuleVersion"/> as a commit does. A version-4 row
        /// (not split-pending) is organized: the load pass never merges, cuts or trims it.
        /// 0 (the default) writes no key, so the row loads as version 1.
        /// </summary>
        public RecordingBuilder WithSplitRuleVersion(int version)
        {
            splitRuleVersion = version;
            return this;
        }

        /// <summary>The <see cref="WithSplitRuleVersion"/> stamp, 0 when unset.</summary>
        public int GetSplitRuleVersion() => splitRuleVersion;

        public double GetStartUT()
        {
            if (points.Count == 0) return 0;
            var ic = CultureInfo.InvariantCulture;
            double ut;
            double.TryParse(points[0].GetValue("ut"), System.Globalization.NumberStyles.Float, ic, out ut);
            return ut;
        }

        /// <summary>Returns the vessel snapshot (may be null).</summary>
        public ConfigNode GetVesselSnapshot() => vesselSnapshot;

        /// <summary>Returns the ghost visual snapshot (may be null).</summary>
        public ConfigNode GetGhostVisualSnapshot() => ghostVisualSnapshot ?? vesselSnapshot;

        /// <summary>
        /// Builds a RECORDING ConfigNode with inline POINT/snapshot data.
        /// Used by unit tests for ConfigNode-level assertions, not for save file injection.
        /// </summary>
        public ConfigNode Build()
        {
            var node = new ConfigNode("RECORDING");
            node.AddValue("vesselName", vesselName);
            node.AddValue("pointCount", points.Count);

            foreach (var pt in points)
                node.AddNode(pt);

            foreach (var seg in orbitSegments)
                node.AddNode(seg);

            foreach (var pe in partEvents)
                node.AddNode(pe);

            foreach (var fe in flagEvents)
                node.AddNode(fe);

            if (!string.IsNullOrEmpty(parentRecordingId))
                node.AddValue("parentRecordingId", parentRecordingId);
            if (!string.IsNullOrEmpty(evaCrewName))
                node.AddValue("evaCrewName", evaCrewName);

            if (!string.IsNullOrEmpty(chainId))
                node.AddValue("chainId", chainId);
            if (chainIndex >= 0)
                node.AddValue("chainIndex", chainIndex);
            if (chainBranch > 0)
                node.AddValue("chainBranch", chainBranch);

            node.AddValue("loopPlayback", loopPlayback.ToString());
            if (!string.IsNullOrEmpty(launchSiteName))
                node.AddValue("launchSiteName", launchSiteName);
            if (!string.IsNullOrEmpty(startSituation))
                node.AddValue("startSituation", startSituation);
            node.AddValue("loopIntervalSeconds", GetLoopIntervalSeconds().ToString("R", CultureInfo.InvariantCulture));
            if (!double.IsNaN(loopEndUT))
                node.AddValue("loopEndUT", loopEndUT.ToString("R", CultureInfo.InvariantCulture));
            if (loopTimeUnit != LoopTimeUnit.Sec)
                node.AddValue("loopTimeUnit", loopTimeUnit.ToString());
            if (loopAnchorVesselId != 0)
                node.AddValue("loopAnchorPid", loopAnchorVesselId.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(loopAnchorBodyName))
                node.AddValue("loopAnchorBodyName", loopAnchorBodyName);

            if (vesselSnapshot != null)
                node.AddNode("VESSEL_SNAPSHOT", vesselSnapshot);

            if (ghostVisualSnapshot != null)
                node.AddNode("GHOST_VISUAL_SNAPSHOT", ghostVisualSnapshot);

            if (spawnedPid != 0)
                node.AddValue("spawnedPid", spawnedPid);

            node.AddValue("lastResIdx", lastResIdx);

            if (!string.IsNullOrEmpty(rewindSaveFileName))
            {
                var ic2 = CultureInfo.InvariantCulture;
                node.AddValue("rewindSave", rewindSaveFileName);
                node.AddValue("rewindResFunds", rewindReservedFunds.ToString("R", ic2));
                node.AddValue("rewindResSci", rewindReservedScience.ToString("R", ic2));
                node.AddValue("rewindResRep", rewindReservedRep.ToString("R", ic2));
            }

            if (terminalState.HasValue)
                node.AddValue("terminalState", terminalState.Value.ToString(CultureInfo.InvariantCulture));
            if (terminalPredicted)
                node.AddValue("terminalPredicted", "True");
            if (terminalRemnantSurvives)
                node.AddValue("terminalRemnantSurvives", "True");
            if (quietDestroyedEnd)
                node.AddValue("quietEnd", "True");
            if (crewDeathRespawns.HasValue)
            {
                node.AddValue("crewDeathRespawn", crewDeathRespawns.Value.ToString());
                if (!double.IsNaN(crewDeathRespawnSeconds))
                    node.AddValue("crewDeathRespawnSec", crewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture));
            }

            if (!double.IsNaN(terrainHeightAtEnd))
                node.AddValue("terrainHeightAtEnd", terrainHeightAtEnd.ToString("R", CultureInfo.InvariantCulture));

            // v6: Controller info
            if (controllers != null)
            {
                var icCtrl = CultureInfo.InvariantCulture;
                for (int i = 0; i < controllers.Count; i++)
                {
                    ConfigNode ctrlNode = node.AddNode("CONTROLLER");
                    ctrlNode.AddValue("type", controllers[i].type ?? "");
                    ctrlNode.AddValue("part", controllers[i].partName ?? "");
                    ctrlNode.AddValue("pid", controllers[i].partPersistentId.ToString(icCtrl));
                }
            }

            // v6: IsDebris
            if (isDebris)
                node.AddValue("isDebris", isDebris.ToString());

            // v12: ParentAnchorRecordingId — sparse, only emitted when debris AND
            // an anchor parent id is set. Mirrors RecordingTreeRecordCodec.SaveRecordingInto's
            // "only when non-null" rule so non-debris recordings stay byte-identical.
            if (isDebris && !string.IsNullOrEmpty(parentAnchorRecordingId))
                node.AddValue("parentAnchorRecordingId", parentAnchorRecordingId);

            // v6: Segment events and track sections (inline for v2)
            if (segmentEvents.Count > 0)
                TrajectoryTextSidecarCodec.SerializeSegmentEvents(new ConfigNodeTrajectorySink(node), segmentEvents);
            if (trackSections.Count > 0)
                TrajectoryTextSidecarCodec.SerializeTrackSections(new ConfigNodeTrajectorySink(node), trackSections);

            // Resource manifests (Phase 11)
            SerializeResourceManifestInto(node);

            // M2 route-proof metadata (sparse, same chokepoint as BuildV3Metadata)
            SerializeRouteProofMetadataInto(node);

            // A3 tool uses (sparse, same chokepoint as BuildV3Metadata)
            SerializeToolUsesInto(node);

            // Delta-v snapshots (sparse, through the production codec)
            DeltaVSnapshotCodec.Serialize(node, deltaVSnapshots);

            // Science data moves (sparse, through the production codec)
            ScienceDataMoveCodec.Serialize(node, scienceDataMoves);
            CrewSeatingCodec.Serialize(node, crewSeatings);
            CrewTakenOutCodec.Serialize(node, crewTakenOut);

            // Foreign anchors (sparse, through the production codec)
            ForeignAnchorList.Serialize(node, foreignAnchors);

            return node;
        }

        /// <summary>
        /// Serializes the route-proof fields (run cargo manifest, harvest
        /// windows, connection windows, start-docked origin proof) through the
        /// production <c>RouteProofCodec</c> chokepoint. No-op when every field
        /// is unset, so pre-route fixture nodes stay byte-identical.
        /// </summary>
        private void SerializeRouteProofMetadataInto(ConfigNode node)
        {
            if (routeRunManifest == null && routeHarvestWindows == null
                && routeConnectionWindows == null && routeOriginProof == null)
                return;

            var proofCarrier = new Recording
            {
                RouteRunManifest = routeRunManifest,
                RouteHarvestWindows = routeHarvestWindows,
                RouteConnectionWindows = routeConnectionWindows,
                RouteOriginProof = routeOriginProof
            };
            RouteProofCodec.SerializeRouteProofMetadata(node, proofCarrier);
        }

        /// <summary>
        /// Writes the tool uses through the production <c>ToolUseFacts.SaveInto</c>; no-op when
        /// none, so fixtures without tool uses stay byte-identical.
        /// </summary>
        private void SerializeToolUsesInto(ConfigNode node)
        {
            if (toolUses == null || toolUses.Count == 0)
                return;
            ToolUseFacts.SaveInto(node, new Recording { RecordingId = GetRecordingId(), ToolUses = toolUses });
        }

        /// <summary>Returns the rewind save file name (may be null).</summary>
        public string GetRewindSaveFileName() => rewindSaveFileName;

        /// <summary>Returns the UT of the last point, or 0 if no points.</summary>
        public double GetEndUT()
        {
            if (points.Count == 0) return 0;
            var ic = CultureInfo.InvariantCulture;
            double ut;
            double.TryParse(points[points.Count - 1].GetValue("ut"), NumberStyles.Float, ic, out ut);
            return ut;
        }

        /// <summary>Returns the format version.</summary>
        public int GetFormatVersion() => formatVersion;

        /// <summary>Returns the recording schema generation.</summary>
        public int GetSchemaGeneration() => schemaGeneration;

        /// <summary>Returns whether loop playback is enabled.</summary>
        public bool GetLoopPlayback() => loopPlayback;
        public double GetLoopEndUT() => loopEndUT;
        public uint GetLoopAnchorVesselId() => loopAnchorVesselId;
        public string GetLoopAnchorBodyName() => loopAnchorBodyName;
        public string GetLaunchSiteName() => launchSiteName;
        public string GetStartSituation() => startSituation;

        /// <summary>
        /// Returns the loop interval in seconds for serialization. When loop playback is
        /// enabled but the caller left the interval below <see cref="LoopTiming.MinCycleDuration"/>
        /// (typically the builder's default of 0.0 — pre-#381 "relaunch with no gap"), auto-derive
        /// the period from trajectory duration so written fixtures never carry a degenerate value
        /// that would spam <c>ResolveLoopInterval</c>'s clamp warning at playback (#412).
        /// Mirrors the UI default where an unset period loops seamlessly at the recording's own
        /// duration. Falls back to <see cref="LoopTiming.DefaultLoopIntervalSeconds"/> if
        /// the trajectory is empty or still below the floor.
        /// </summary>
        public double GetLoopIntervalSeconds()
        {
            if (!loopPlayback)
                return loopIntervalSeconds;
            if (loopIntervalSeconds >= LoopTiming.MinCycleDuration)
                return loopIntervalSeconds;

            if (points.Count >= 2)
            {
                double duration = GetEndUT() - GetStartUT();
                if (duration >= LoopTiming.MinCycleDuration)
                    return duration;
            }
            return LoopTiming.DefaultLoopIntervalSeconds;
        }

        /// <summary>Returns the raw loop interval field as set by the caller (no auto-derivation).</summary>
        public double GetRawLoopIntervalSeconds() => loopIntervalSeconds;

        /// <summary>Returns the terminal state (null if not set).</summary>
        public int? GetTerminalState() => terminalState;

        /// <summary>
        /// Returns the opt-in <see cref="MergeState"/> override, or null when the
        /// fixture never called <see cref="WithMergeState"/> (leave the recording
        /// at its default).
        /// </summary>
        public MergeState? GetMergeState() => mergeState;

        /// <summary>Returns the terrain height at end.</summary>
        public double GetTerrainHeightAtEnd() => terrainHeightAtEnd;

        /// <summary>Returns the recorded terminal orbit (null if not set).</summary>
        public OrbitSegment? GetTerminalOrbit() => terminalOrbit;

        /// <summary>Returns the recorded terminal surface position (null if not set).</summary>
        public SurfacePosition? GetTerminalPosition() => terminalPosition;

        /// <summary>Returns the recording groups list.</summary>
        public List<string> GetRecordingGroups() => recordingGroups;

        /// <summary>Returns the segment phase (may be null).</summary>
        public string GetSegmentPhase() => segmentPhase;

        /// <summary>Returns the segment body name (may be null).</summary>
        public string GetSegmentBodyName() => segmentBodyName;

        /// <summary>Returns whether playback is enabled.</summary>
        public bool GetPlaybackEnabled() => playbackEnabled;

        /// <summary>Returns the chain ID (may be null).</summary>
        public string GetChainId() => chainId;

        /// <summary>Returns the chain index (-1 if not set).</summary>
        public int GetChainIndex() => chainIndex;

        /// <summary>Returns the chain branch (-1 if not set).</summary>
        public int GetChainBranch() => chainBranch;

        /// <summary>Returns the parent recording ID (may be null).</summary>
        public string GetParentRecordingId() => parentRecordingId;

        public string GetRecordedVesselGuid() => recordedVesselGuid;

        public uint? GetVesselPersistentIdOverride() => vesselPersistentIdOverride;

        /// <summary>Returns the EVA crew name (may be null).</summary>
        public string GetEvaCrewName() => evaCrewName;

        /// <summary>Returns the rewind reserved funds.</summary>
        public double GetRewindReservedFunds() => rewindReservedFunds;

        /// <summary>Returns the rewind reserved science.</summary>
        public double GetRewindReservedScience() => rewindReservedScience;

        /// <summary>Returns the rewind reserved reputation.</summary>
        public float GetRewindReservedRep() => rewindReservedRep;

        /// <summary>Returns the controllers list (may be null).</summary>
        public List<ControllerInfo> GetControllers() => controllers;

        /// <summary>Returns whether this recording is debris.</summary>
        public bool GetIsDebris() => isDebris;

        /// <summary>Returns the v13 debris parent-anchor recording id (may be null).</summary>
        public string GetParentAnchorRecordingId() => parentAnchorRecordingId;
    }
}
