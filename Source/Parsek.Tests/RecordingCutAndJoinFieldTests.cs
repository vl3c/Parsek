using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Tests.SaveRoundTrip;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a cut leaves of one field's value on the two halves.</summary>
    internal enum CutFate
    {
        /// <summary>Both halves carry the recording's value.</summary>
        BothHalves,
        /// <summary>The half that starts where the recording starts keeps it; the other is blank.</summary>
        FirstHalf,
        /// <summary>The half that ends where the recording ends takes it; the first is blank.</summary>
        SecondHalf,
        /// <summary>Neither half carries it (recomputed, or no longer true of a part).</summary>
        Neither,
        /// <summary>Each half gets a value of its own (a list divided at the cut, a new id).</summary>
        Divided,
        /// <summary>A recording with this value set is not cut.</summary>
        NotCut,
    }

    /// <summary>What a join leaves of one field's values on the one recording that remains.</summary>
    internal enum JoinFate
    {
        /// <summary>The earlier row's value stands; the later row's is dropped.</summary>
        Earlier,
        /// <summary>The later row's value replaces the earlier one, blank included.</summary>
        Later,
        /// <summary>The later row's value, or the earlier row's when the later has none.</summary>
        LaterWhenSet,
        /// <summary>The earlier row's value, or the later row's when the earlier has none.</summary>
        EarlierWhenSet,
        /// <summary>Neither row's value is kept (recomputed).</summary>
        Cleared,
        /// <summary>Both rows' values are combined.</summary>
        Combined,
        /// <summary>Two rows that differ in it, or that carry it, are not joined.</summary>
        NotJoined,
    }

    /// <summary>
    /// What every field of <see cref="Recording"/> does when a recording is cut in two or two are
    /// joined. A field added to <see cref="Recording"/> reds
    /// <see cref="RecordingCutAndJoinFieldTests.EveryField_StatesItsFate"/> until it is listed
    /// here, and a listed fate that is not what the code does reds the measuring tests.
    /// </summary>
    internal static class RecordingFieldFates
    {
        internal sealed class Entry
        {
            internal CutFate Cut;
            internal CutFate ReFlyCut;
            internal JoinFate Join;
            internal string Why;
        }

        private static Dictionary<string, Entry> all;
        internal static IReadOnlyDictionary<string, Entry> All => all ?? (all = Build());

        private sealed class Table
        {
            internal readonly Dictionary<string, Entry> Rows = new Dictionary<string, Entry>(StringComparer.Ordinal);

            internal Table Add(string why, CutFate cut, JoinFate join, params string[] names)
            {
                foreach (string n in names)
                    Rows.Add(n, new Entry { Cut = cut, ReFlyCut = cut, Join = join, Why = why });
                return this;
            }

            /// <summary>The Re-Fly cut does something else with fields already listed.</summary>
            internal Table ReFlyDiffers(string why, CutFate cut, params string[] names)
            {
                foreach (string n in names)
                {
                    Rows[n].ReFlyCut = cut;
                    Rows[n].Why += "; Re-Fly cut: " + why;
                }
                return this;
            }
        }

        private static Dictionary<string, Entry> Build() => new Table()
            .Add("the row that keeps its id keeps its file names; the other half is a new recording in the same tree",
                CutFate.Divided, JoinFate.Earlier,
                "RecordingId", "TreeOrder")
            .Add("which vessel, launch, flight and tree this is",
                CutFate.BothHalves, JoinFate.Earlier,
                "VesselName", "RecordedVesselName", "VesselPersistentId", "RecordedVesselGuid", "TreeId",
                "ParentRecordingId", "EvaCrewName", "Generation", "PreLaunchFunds", "PreLaunchScience",
                "PreLaunchReputation", "GhostVisualSnapshot")
            .Add("which session and rewind point made it",
                CutFate.BothHalves, JoinFate.Earlier,
                "CreatingSessionId", "ProvisionalForRpId")
            .Add("set only on a flight not committed yet, which the pass never cuts",
                CutFate.BothHalves, JoinFate.Earlier,
                "SupersedeTargetId")
            .Add("one switch segment stays one segment",
                CutFate.BothHalves, JoinFate.Earlier,
                "SwitchSegmentSessionId")
            .Add("the ship's control points, unless only the later row knows them",
                CutFate.BothHalves, JoinFate.EarlierWhenSet,
                "Controllers")
            .Add("parent-anchored rows and debris are never joined",
                CutFate.BothHalves, JoinFate.NotJoined,
                "IsDebris", "ParentAnchorRecordingId")
            .Add("only debris carries it, and debris is never joined",
                CutFate.BothHalves, JoinFate.Earlier,
                "UndockedHalf")
            .Add("the chain is what ties the halves together, and rows of two chains are not joined",
                CutFate.BothHalves, JoinFate.NotJoined,
                "ChainId")
            .Add("the second half is the next piece; only neighbours are joined",
                CutFate.Neither, JoinFate.NotJoined,
                "ChainIndex")
            .Add("a branch above 0 is never written since 1.0, and a row that has one is not joined",
                CutFate.FirstHalf, JoinFate.NotJoined,
                "ChainBranch")
            .Add("each half is named again from its own sections; rows of two phases or bodies stay apart",
                CutFate.Neither, JoinFate.NotJoined,
                "SegmentPhase", "SegmentBodyName")
            .Add("a cut made under one rule version stays under it, and rows of two versions or roles stay apart",
                CutFate.BothHalves, JoinFate.NotJoined,
                "SplitRuleVersion", "SegmentRole")
            .Add("both rows of a join are waiting for this pass, or they are not joined",
                CutFate.BothHalves, JoinFate.Earlier,
                "SplitPending")
            .Add("the commit's end is the later half's; the pass that joins two rows clears it when it is done",
                CutFate.SecondHalf, JoinFate.Earlier,
                "SplitCommitEnd")
            .Add("how open the Re-Fly slot is goes with the ending, and the more open of two rows wins",
                CutFate.BothHalves, JoinFate.LaterWhenSet,
                "MergeState")
            .Add("the flown path, by time",
                CutFate.Divided, JoinFate.Combined,
                "Points", "OrbitSegments", "TrackSections", "PartEvents", "FlagEvents", "SegmentEvents",
                "DeltaVSnapshots", "ScienceDataMoves", "CrewSeatings", "CrewTakenOutAlive", "FlightNotes", "RouteConnectionWindows", "ToolUses")
            .Add("mining runs, by time; a row that has one is not joined",
                CutFate.Divided, JoinFate.NotJoined,
                "RouteHarvestWindows")
            .Add("a half did not do the whole run, and two runs are one only with the same parts",
                CutFate.Neither, JoinFate.Combined,
                "RouteRunManifest")
            .Add("read again from the sections each row holds",
                CutFate.Neither, JoinFate.NotJoined,
                "ForeignAnchors")
            .Add("worked out again from the path each row holds",
                CutFate.Neither, JoinFate.Cleared,
                "ExplicitStartUT", "ExplicitEndUT", "EndpointPhase", "EndpointBodyName", "CachedStats",
                "CachedStatsPointCount", "LoopSyncParentIdx")
            .Add("the newer layout of the two rows, and both halves are written out again",
                CutFate.BothHalves, JoinFate.LaterWhenSet,
                "RecordingFormatVersion", "FilesDirty")
            .Add("the start of the flight",
                CutFate.FirstHalf, JoinFate.Earlier,
                "StartBodyName", "StartBiome", "StartSituation", "LaunchSiteName", "StartResources",
                "StartInventory", "StartInventorySlots", "StartCrew", "RouteOriginProof", "ParentBranchPointId")
            .Add("the save to rewind to and what was held then belong to the launch",
                CutFate.FirstHalf, JoinFate.Earlier,
                "RewindSaveFileName", "RewindReservedFunds", "RewindReservedScience", "RewindReservedRep")
            .Add("read once, at the commit that follows the flight, before any join",
                CutFate.FirstHalf, JoinFate.Earlier,
                "RunManifestVoided", "DistanceFromLaunch")
            .Add("the end of the flight",
                CutFate.SecondHalf, JoinFate.LaterWhenSet,
                "TerminalStateValue", "TerminalPredicted", "TerminalRemnantSurvives", "QuietDestroyedEnd",
                "ExplodedAtEnd",
                "GroundScanEndOrbit", "RecoveredCrewNames", "GroundScienceClusterNode", "TerminalOrbitInclination",
                "TerminalOrbitEccentricity", "TerminalOrbitSemiMajorAxis", "TerminalOrbitLAN",
                "TerminalOrbitArgumentOfPeriapsis", "TerminalOrbitMeanAnomalyAtEpoch", "TerminalOrbitEpoch",
                "TerminalOrbitBody", "TerminalPosition", "TerrainHeightAtEnd", "SurfacePos", "VesselSnapshot",
                "EndResources", "EndInventory", "EndInventorySlots", "EndCrew", "CrewDeathRespawns",
                "CrewDeathRespawnSeconds", "DockTargetVesselPid", "TransferTargetVesselPid", "TransferKind")
            .Add("names the end itself, so the seam's own text never stands in for a blank one; a destroyed row takes no later row",
                CutFate.SecondHalf, JoinFate.Later,
                "EndBiome", "VesselSituation", "VesselDestroyed")
            .Add("who lived is worked out again from the ending a join takes over",
                CutFate.SecondHalf, JoinFate.Earlier,
                "CrewEndStates", "CrewEndStatesResolved")
            .Add("the real vessel stands for the end of the flight",
                CutFate.SecondHalf, JoinFate.LaterWhenSet,
                "VesselSpawned", "SpawnedVesselPersistentId")
            .Add("goes with the ending in a join; the cut copies it and only a row with an ending reads it",
                CutFate.BothHalves, JoinFate.LaterWhenSet,
                "StockHeldVesselUT", "MergedAwayUT")
            .Add("where the vessel split next; moved to the later half when that split is after the cut",
                CutFate.FirstHalf, JoinFate.Later,
                "ChildBranchPointId")
            .Add("says the first half's snapshot went to the later half, so it follows the later row's",
                CutFate.FirstHalf, JoinFate.Later,
                "VesselSnapshotGivenAway")
            .Add("read only while the flight is being committed, before the cut",
                CutFate.FirstHalf, JoinFate.LaterWhenSet,
                "SceneExitSituation", "MaxDistanceFromLaunch")
            .Add("it is about the row's end. The optimizer pass moves it, not SplitAtSection: SplitLaterFlightOffLiveCopy needs it to stay on the old tip",
                CutFate.SecondHalf, JoinFate.LaterWhenSet,
                "TerminalSpawnSupersededByRecordingId")
            .Add("the player's choices for the row",
                CutFate.BothHalves, JoinFate.NotJoined,
                "PlaybackEnabled", "Hidden", "LoopPlayback", "LoopIntervalSeconds", "LoopAnchorVesselId",
                "RecordingGroups", "FolderMergeHold", "SettingsHold")
            .Add("read only beside LoopPlayback, which keeps rows apart",
                CutFate.BothHalves, JoinFate.Earlier,
                "LoopTimeUnit", "LoopAnchorBodyName")
            .Add("a row with its own loop range is neither cut nor joined",
                CutFate.NotCut, JoinFate.NotJoined,
                "LoopStartUT", "LoopEndUT")
            .Add("the automatic folder of a lone flight; its group is in RecordingGroups",
                CutFate.FirstHalf, JoinFate.Earlier,
                "AutoAssignedStandaloneGroupName")
            .Add("progress of one spawn attempt, started over on a new row",
                CutFate.FirstHalf, JoinFate.Earlier,
                "SpawnAttempts", "CollisionBlockCount", "SpawnAbandoned", "WalkbackExhausted",
                "DuplicateBlockerRecovered", "SpawnDeathCount", "SpawnedDebrisGone", "LastAppliedResourceIndex",
                "TerminalSpawnSafetyDeferred", "TerminalSpawnCannotSpawnSafely", "TerminalSpawnSafetyReasonCode",
                "TerminalSpawnSafetyReason", "TerminalSpawnSafetyDecisionUT", "TerminalSpawnNextAttemptUT",
                "TerminalSpawnSafetyAltitude", "TerminalSpawnSafetySafeAltitude",
                "TerminalSpawnSafetyPeriapsisAltitude", "TerminalSpawnSafetyApoapsisAltitude",
                "TerminalSpawnSafetyPressure")
            .Add("written by a rewind on rows already cut and joined at their commit",
                CutFate.FirstHalf, JoinFate.Earlier,
                "SpawnSuppressedByRewind", "SpawnSuppressedByRewindReason", "SpawnSuppressedByRewindUT")
            .Add("the files on disk under this row's id; the new half has none yet",
                CutFate.FirstHalf, JoinFate.Earlier,
                "RecordingSchemaGeneration", "SidecarEpoch", "SidecarEpochAdvancePending", "PrecHash",
                "VesselSnapshotHash", "GhostSnapshotHash", "GhostSnapshotMode", "SidecarVersionsResolved",
                "SidecarLoadFailed", "SidecarLoadFailureReason", "VesselSnapshotHydrationFailed",
                "LoadedTrajectorySchemaGeneration", "LoadedTrajectoryMagicTag", "LoadedTrajectorySchemaCompatible",
                "LoadedTrajectorySchemaFailureReason", "SidecarUnreadableKeptPayloadSize",
                "SidecarUnreadableKeptCommittedCopy")
            .Add("a row whose file could not be read is left as it is",
                CutFate.NotCut, JoinFate.NotJoined,
                "SidecarUnreadableKept")
            .Add("what a Re-Fly in progress reads of its own row",
                CutFate.FirstHalf, JoinFate.Earlier,
                "PreReFlyAnchorSessionId", "PreReFlyAnchorPoints", "PreReFlyAnchorOrbitSegments",
                "PreReFlyAnchorTrackSections", "cachedPreReFlyAnchorRecordingSessionId")
            .Add("built from the fields above when first asked for, so null here",
                CutFate.BothHalves, JoinFate.LaterWhenSet,
                "cachedPreReFlyAnchorRecording")
            .Add("state of this session, never saved",
                CutFate.FirstHalf, JoinFate.Earlier,
                "RestoredFromCommittedTreeThisFrame", "IsDetachedSyntheticSnapshot", "CommittedTreePositionHint",
                "ShipRowOf", "Tail")
            .Add("what a read view holds of its launch; not set on every stored recording",
                CutFate.FirstHalf, JoinFate.Earlier,
                "ViewPathKey", "ViewLeftOn")
            .Add("a cache that checks what it was built from",
                CutFate.FirstHalf, JoinFate.Earlier,
                "CoastBridgeCache", "SegmentBodyDisplayLabelCacheValid", "SegmentBodyDisplayLabelCache",
                "SegmentBodyDisplayLabelCachePointCount", "SegmentBodyDisplayLabelCacheTrackSectionCount",
                "SegmentBodyDisplayLabelCacheSegmentBodyName", "SegmentBodyDisplayLabelCacheStartBodyName",
                "SegmentBodyDisplayLabelCacheLastPointBodyName", "BodyTransitionSequenceCache",
                "BodyTransitionSequenceCachePointCount", "BodyTransitionSequenceCacheTrackSectionCount",
                "BodyTransitionSequenceCacheSegmentBodyName", "BodyTransitionSequenceCacheStartBodyName",
                "BodyTransitionSequenceCacheLastPointBodyName", "boundsMemo")
            .ReFlyDiffers("the cut-off half is replaced, never waiting for a flight itself",
                CutFate.FirstHalf,
                "SupersedeTargetId", "SwitchSegmentSessionId", "FolderMergeHold", "SettingsHold")
            .ReFlyDiffers("both halves stay on the row's branch",
                CutFate.BothHalves,
                "ChainBranch")
            .ReFlyDiffers("the cut is not a phase change, so the body stands",
                CutFate.BothHalves,
                "SegmentBodyName")
            .ReFlyDiffers("the merge has to cut here; the range stays with the id it was set on",
                CutFate.FirstHalf,
                "LoopStartUT", "LoopEndUT", "SidecarUnreadableKept")
            .ReFlyDiffers("the replaced half never spawns, so the stamp does not move",
                CutFate.FirstHalf,
                "VesselSpawned", "SpawnedVesselPersistentId")
            .ReFlyDiffers("the replaced half never spawns, so the mark does not move",
                CutFate.FirstHalf,
                "TerminalSpawnSupersededByRecordingId")
            .ReFlyDiffers("renumbered with the list",
                CutFate.Divided,
                "LoopSyncParentIdx")
            .Rows;
    }
    /// <summary>
    /// Measures <see cref="RecordingFieldFates"/> through the code that runs in a game: the
    /// optimizer pass (<see cref="CommittedListOptimizer.RunOptimizationPass()"/>) for the cut and
    /// the join, and the Re-Fly merge's <see cref="RecordingTreeSplitter.SplitOriginAtRewindUT"/>.
    /// One field at a time is given a value no default produces; the recordings that come out are
    /// compared with that value and with the same run without it.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingCutAndJoinFieldTests : IDisposable
    {
        private const double Start = 0, Cut = 100, End = 200;

        private static readonly Dictionary<string, FieldInfo> Fields =
            FieldRoundTrip.GetFields(typeof(Recording)).ToDictionary(FieldRoundTrip.LogicalName, StringComparer.Ordinal);
        private static readonly FieldRoundTrip Comparer = new FieldRoundTrip(new FieldSpec[0]);

        private readonly bool priorStoreSuppress = RecordingStore.SuppressLogging;

        public RecordingCutAndJoinFieldTests() { Reset(); }

        public void Dispose()
        {
            Reset();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- the recordings

        private static TrajectoryPoint Point(double ut, double lift) => new TrajectoryPoint
        {
            ut = ut, altitude = 50000 + ut * 100 + lift, latitude = ut * 0.01, longitude = ut * 0.02,
            bodyName = "Kerbin", rotation = Quaternion.identity, velocity = new Vector3(100, 0, 0),
        };

        private static List<TrajectoryPoint> PointsOver(double from, double to, double lift)
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = from; ut <= to; ut += 10) points.Add(Point(ut, lift));
            return points;
        }

        private static List<TrackSection> SectionsOver(double from, double to, double lift)
        {
            var sections = new List<TrackSection>();
            if (from < Cut) sections.Add(Section(SegmentEnvironment.Atmospheric, from, Math.Min(to, Cut), lift));
            // Under thrust to the end: the pass trims an idle tail.
            if (to > Cut) sections.Add(Section(SegmentEnvironment.ExoPropulsive, Math.Max(from, Cut), to, lift));
            return sections;
        }

        private static TrackSection Section(SegmentEnvironment environment, double from, double to, double lift) =>
            new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = to,
                sampleRateHz = 1f, minAltitude = float.NaN, maxAltitude = float.NaN, frames = PointsOver(from, to, lift),
            };

        private static Recording Row(string id, double from, double to)
        {
            return new Recording
            {
                RecordingId = id, VesselName = "Ship", TreeId = "tree", VesselPersistentId = 4242u,
                RecordedVesselGuid = "0123456789abcdef0123456789abcdef",
                Points = PointsOver(from, to, 0), TrackSections = SectionsOver(from, to, 0),
            };
        }

        /// <summary>A recording with every field filled; lists of dated entries get one at
        /// <paramref name="early"/> and one at <paramref name="late"/>.</summary>
        private static Recording Filled(int seed, double from, double to, double early, double late)
        {
            Recording rec = new FieldRoundTrip(RecordingMetadataSpecs.All(), seed).Build<Recording>();
            rec.Points = PointsOver(from, to, seed + 1);
            rec.TrackSections = SectionsOver(from, to, seed + 1);
            Date(rec.PartEvents, early, late, (e, ut) => { e.ut = ut; e.eventType = PartEventType.LightOn; return e; });
            Date(rec.SegmentEvents, early, late, (e, ut) => { e.ut = ut; e.type = SegmentEventType.CrewLost; return e; });
            Date(rec.FlagEvents, early, late, (e, ut) => { e.ut = ut; return e; });
            Date(rec.OrbitSegments, early, late, (e, ut) => { e.startUT = ut; e.endUT = ut + 5; e.bodyName = "Kerbin"; return e; });
            Date(rec.ScienceDataMoves, early, late, (e, ut) => { e.UT = ut; return e; });
            Date(rec.ToolUses, early, late, (e, ut) => { e.FirstUT = ut; return e; });
            Date(rec.CrewSeatings, early, late, (e, ut) => { e.UT = ut; return e; });
            Date(rec.CrewTakenOutAlive, early, late, (e, ut) => { e.UT = ut; return e; });
            Date(rec.FlightNotes, early, late, (e, ut) => { e.UT = ut; return e; });
            Date(rec.RouteConnectionWindows, early, late, (e, ut) => { e.DockUT = ut; e.UndockUT = ut + 5; return e; });
            Date(rec.RouteHarvestWindows, early, late, (e, ut) => { e.StartUT = ut; e.EndUT = ut + 5; return e; });
            Date(rec.DeltaVSnapshots, early, late, (e, ut) => new DeltaVSnapshot(
                ut, e.Trigger, DeltaVSnapshotStatus.Ok, seed + 1, seed + 2, seed + 3, null));
            // Two runs of one transport: the join composes their manifests only on equal parts.
            rec.RouteRunManifest.TransportPartPersistentIds = new List<uint> { 7u };
            rec.ExplicitStartUT = from - 5;
            rec.ExplicitEndUT = to + 5;
            rec.GroundScanEndOrbit = true;
            rec.MergeState = MergeState.CommittedProvisional;
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion + 1 + seed;
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionPassRules;
            rec.SettingsHold = (int)SettingsHoldKind.Merge;
            rec.VesselDestroyed = true;
            // Never what a row's own path answers, so a phase worked out again is told from one handed on.
            rec.EndpointPhase = RecordingEndpointPhase.SurfacePosition;
            return rec;
        }

        private static void Date<T>(List<T> entries, double early, double late, Func<T, double, T> at)
        {
            entries[0] = at(entries[0], early);
            entries[1] = at(entries[1], late);
        }

        // ---------------------------------------------------------------- one field at a time

        // Fields the code reads only beside others get those too: the end's extras only with an
        // ending of the kind that has them, an orbit's elements only with its body, and so on.
        private static void Give(Recording to, string name, Recording from)
        {
            switch (name)
            {
                case "Points": Copy(to, from, "TrackSections"); break;
                case "TransferKind": Copy(to, from, "TransferTargetVesselPid"); break;
                case "CrewDeathRespawns": Copy(to, from, "CrewEndStates", "CrewDeathRespawnSeconds"); break;
                case "CrewDeathRespawnSeconds": Copy(to, from, "CrewEndStates", "CrewDeathRespawns"); break;
                case "SpawnedVesselPersistentId":
                case "VesselSpawned":
                    to.TerminalStateValue = TerminalState.Landed; Copy(to, from, "SpawnedVesselPersistentId"); break;
                case "MergeState":
                case "StockHeldVesselUT":
                case "MergedAwayUT":
                case "GroundScienceClusterNode": to.TerminalStateValue = TerminalState.Landed; break;
                case "RecoveredCrewNames": to.TerminalStateValue = TerminalState.Recovered; break;
                case "TerminalPredicted":
                case "TerminalRemnantSurvives":
                case "ExplodedAtEnd":
                case "QuietDestroyedEnd": to.TerminalStateValue = TerminalState.Destroyed; break;
                case "GroundScanEndOrbit":
                    to.TerminalStateValue = TerminalState.Orbiting; to.TerminalPredicted = true; break;
                default:
                    if (name.StartsWith("TerminalOrbit", StringComparison.Ordinal)) Copy(to, from, "TerminalOrbitBody");
                    break;
            }
            Copy(to, from, name);
        }

        private static void Copy(Recording to, Recording from, params string[] names)
        {
            foreach (string n in names) Fields[n].SetValue(to, OwnList(Fields[n].GetValue(from)));
        }

        // The operations edit lists in place, and the filled recording is read again afterwards.
        private static object OwnList(object value) =>
            value is System.Collections.IList && value.GetType().IsGenericType
                ? Activator.CreateInstance(value.GetType(), value)
                : value;

        // Session state and caches DeepClone leaves at their defaults on purpose: a clone is a
        // copy of the flight, not of what this session has loaded or worked out for it.
        private static readonly HashSet<string> NotCloned = new HashSet<string>(StringComparer.Ordinal)
        {
            "LoadedTrajectorySchemaGeneration", "LoadedTrajectoryMagicTag", "LoadedTrajectorySchemaCompatible",
            "LoadedTrajectorySchemaFailureReason", "VesselSnapshotHydrationFailed", "CoastBridgeCache",
            "SegmentBodyDisplayLabelCacheValid", "SegmentBodyDisplayLabelCache", "SegmentBodyDisplayLabelCachePointCount",
            "SegmentBodyDisplayLabelCacheTrackSectionCount", "SegmentBodyDisplayLabelCacheSegmentBodyName",
            "SegmentBodyDisplayLabelCacheStartBodyName", "SegmentBodyDisplayLabelCacheLastPointBodyName",
            "BodyTransitionSequenceCache", "BodyTransitionSequenceCachePointCount",
            "BodyTransitionSequenceCacheTrackSectionCount", "BodyTransitionSequenceCacheSegmentBodyName",
            "BodyTransitionSequenceCacheStartBodyName", "BodyTransitionSequenceCacheLastPointBodyName",
            "RestoredFromCommittedTreeThisFrame", "cachedPreReFlyAnchorRecordingSessionId",
            "IsDetachedSyntheticSnapshot", "CommittedTreePositionHint", "ShipRowOf", "Tail", "ViewPathKey", "ViewLeftOn",
            "boundsMemo",
        };

        private static object Value(Recording rec, string name) => Fields[name].GetValue(rec);

        private static bool Same(object a, object b) => Comparer.Diff(a, b, "").Count == 0;

        // ---------------------------------------------------------------- the three operations

        private static List<Recording> Commit(params Recording[] rows)
        {
            Reset();
            var tree = new RecordingTree
            {
                Id = "tree", TreeName = "tree", RootRecordingId = rows[0].RecordingId, ActiveRecordingId = "none",
            };
            foreach (Recording row in rows)
            {
                tree.AddOrReplaceRecording(row);
                RecordingStore.AddCommittedInternal(row);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            return rows.ToList();
        }

        private static List<Recording> OptimizerCut(Action<Recording> give)
        {
            Recording rec = Row("whole", Start, End);
            give(rec);
            Commit(rec);
            CommittedListOptimizer.RunOptimizationPass();
            return RecordingStore.CommittedRecordings.ToList();
        }

        private static List<Recording> ReFlyCut(Action<Recording> give)
        {
            Recording rec = Row("whole", Start, End);
            give(rec);
            Commit(rec);
            var marker = new ReFlySessionMarker
            {
                SessionId = "session", TreeId = "tree", ActiveReFlyRecordingId = "fork",
                OriginChildRecordingId = rec.RecordingId, SupersedeTargetId = rec.RecordingId,
                RewindPointUT = Cut, InvokedUT = Cut,
            };
            RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            return RecordingStore.CommittedRecordings.ToList();
        }

        private static List<Recording> Join(Action<Recording> giveEarlier, Action<Recording> giveLater)
        {
            Recording earlier = Row("earlier", Start, Cut), later = Row("later", Cut, End);
            earlier.ChainId = later.ChainId = "chain";
            earlier.ChainIndex = 0;
            later.ChainIndex = 1;
            earlier.SegmentPhase = later.SegmentPhase = "exo";
            earlier.SegmentBodyName = later.SegmentBodyName = "Kerbin";
            // One environment on both, so the pass has nothing to cut again.
            earlier.TrackSections[0] = Section(SegmentEnvironment.ExoPropulsive, Start, Cut, 0);
            giveEarlier(earlier);
            giveLater(later);
            Commit(earlier, later);
            CommittedListOptimizer.RunOptimizationPass();
            return RecordingStore.CommittedRecordings.ToList();
        }

        private static CutFate MeasureCut(
            Func<Action<Recording>, List<Recording>> cut, string name, Recording filled, List<Recording> untouched)
        {
            List<Recording> halves = cut(rec => Give(rec, name, filled));
            if (halves.Count != 2) return CutFate.NotCut;
            object given = Value(filled, name);
            bool firstHas = Same(Value(halves[0], name), given), secondHas = Same(Value(halves[1], name), given);
            bool firstBlank = !firstHas && Same(Value(halves[0], name), Value(untouched[0], name));
            bool secondBlank = !secondHas && Same(Value(halves[1], name), Value(untouched[1], name));
            if (firstHas && secondHas) return CutFate.BothHalves;
            if (firstHas && secondBlank) return CutFate.FirstHalf;
            if (firstBlank && secondHas) return CutFate.SecondHalf;
            if (firstBlank && secondBlank) return CutFate.Neither;
            return CutFate.Divided;
        }

        private static JoinFate MeasureJoin(string name, Recording early, Recording late, List<Recording> untouched)
        {
            Action<Recording> nothing = rec => { }, giveEarly = rec => Give(rec, name, early), giveLate = rec => Give(rec, name, late);
            List<Recording> onlyEarlier = Join(giveEarly, nothing), onlyLater = Join(nothing, giveLate), both = Join(giveEarly, giveLate);
            if (onlyLater.Count != 1) return JoinFate.NotJoined;

            object earlyValue = Value(early, name), lateValue = Value(late, name), blank = Value(untouched[0], name);
            Func<List<Recording>, bool> foreign = rows => rows.Count == 1 && !Same(Value(rows[0], name), earlyValue)
                && !Same(Value(rows[0], name), lateValue) && !Same(Value(rows[0], name), blank);
            if (foreign(onlyEarlier) || foreign(onlyLater) || foreign(both)) return JoinFate.Combined;

            bool keepsEarlier = onlyEarlier.Count == 1 && Same(Value(onlyEarlier[0], name), earlyValue);
            bool takesLater = Same(Value(onlyLater[0], name), lateValue);
            if (!takesLater) return keepsEarlier ? JoinFate.Earlier : JoinFate.Cleared;
            if (!keepsEarlier) return JoinFate.Later;
            return both.Count != 1 || Same(Value(both[0], name), lateValue) ? JoinFate.LaterWhenSet : JoinFate.EarlierWhenSet;
        }

        // ---------------------------------------------------------------- the tests

        private static void AssertFates<T>(
            string what, Func<string, T> measure, Func<RecordingFieldFates.Entry, T> stated) where T : struct
        {
            var wrong = new List<string>();
            foreach (string name in Fields.Keys)
            {
                if (!RecordingFieldFates.All.TryGetValue(name, out RecordingFieldFates.Entry entry)) continue;
                T measured = measure(name);
                if (!measured.Equals(stated(entry)))
                    wrong.Add(name + ": stated " + stated(entry) + ", measured " + measured + " (" + entry.Why + ")");
            }
            Assert.True(wrong.Count == 0, what + ": " + wrong.Count
                + " Recording field(s) do not do what RecordingFieldFates states:\n  " + string.Join("\n  ", wrong));
        }

        // catches: a field added to Recording that nobody decided about, so a cut or a join drops it silently.
        [Fact]
        public void EveryField_StatesItsFate()
        {
            List<string> missing = Fields.Keys.Except(RecordingFieldFates.All.Keys).ToList();
            List<string> stale = RecordingFieldFates.All.Keys.Except(Fields.Keys).ToList();
            Assert.True(missing.Count == 0, "Recording field(s) with no stated fate; say in RecordingFieldFates what a cut "
                + "and a join do with them: " + string.Join(", ", missing));
            Assert.True(stale.Count == 0, "RecordingFieldFates names field(s) Recording no longer has: " + string.Join(", ", stale));
        }

        [Fact]
        public void OptimizerCut_DoesWhatEachFieldStates()
        {
            Recording filled = Filled(0, Start, End, 50, 150);
            List<Recording> untouched = OptimizerCut(rec => { });
            Assert.Equal(2, untouched.Count);
            AssertFates("optimizer cut", name => MeasureCut(OptimizerCut, name, filled, untouched), e => e.Cut);
        }

        [Fact]
        public void ReFlyCut_DoesWhatEachFieldStates()
        {
            Recording filled = Filled(0, Start, End, 50, 150);
            List<Recording> untouched = ReFlyCut(rec => { });
            Assert.Equal(2, untouched.Count);
            AssertFates("Re-Fly cut", name => MeasureCut(ReFlyCut, name, filled, untouched), e => e.ReFlyCut);
        }

        [Fact]
        public void Join_DoesWhatEachFieldStates()
        {
            Recording early = Filled(0, Start, Cut, 30, 50), late = Filled(50000, Cut, End, 130, 150);
            List<Recording> untouched = Join(rec => { }, rec => { });
            Assert.Single(untouched);
            AssertFates("join", name => MeasureJoin(name, early, late, untouched), e => e.Join);
        }

        // catches: a field added to Recording but not to DeepClone, so an undone Re-Fly split
        // puts back a recording without it.
        [Fact]
        public void DeepClone_CopiesEveryFieldButSessionState()
        {
            Recording filled = Filled(0, Start, End, 50, 150), clone = Recording.DeepClone(filled);
            List<string> lost = Fields.Keys.Where(name => !Same(Value(clone, name), Value(filled, name))).ToList();
            Assert.Equal(NotCloned.OrderBy(n => n, StringComparer.Ordinal), lost.OrderBy(n => n, StringComparer.Ordinal));
        }
    }
}
