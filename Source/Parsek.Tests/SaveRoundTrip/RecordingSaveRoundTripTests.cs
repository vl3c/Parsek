using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// The field contracts of the recording metadata a RECORDING node in the .sfs carries,
    /// shared by the per-recording round-trip and the tree round-trip. Every field of
    /// <see cref="Recording"/> not listed here must survive
    /// <c>RecordingTreeRecordCodec.SaveRecordingInto</c> + <c>LoadRecordingFrom</c>.
    /// </summary>
    internal static class RecordingMetadataSpecs
    {
        private const string TrajectorySidecar =
            "trajectory sidecar, covered by TrajectorySidecarRoundTripTests";
        private const string SnapshotSidecar =
            "vessel / ghost snapshot sidecar (_vessel.craft / _ghost.craft), not the RECORDING node";
        private const string HydrationState =
            "runtime sidecar-hydration state set by LoadRecordingFiles for this session";
        private const string DisplayCache =
            "runtime memo keyed by a content signature, rebuilt on first read";
        private const string SpawnRetryState =
            "per-session spawn retry / give-up bookkeeping, deliberately reset so a reload retries the spawn";
        private const string SpawnSafetyVerdict =
            "terminal-orbit spawn-safety verdict detail, re-derived from the terminal orbit on the next spawn "
            + "attempt (only the durable refusal flag + reason code persist)";

        /// <summary>16 lower-case hex characters: the only shape the sidecar-hash reader accepts.</summary>
        internal static int hashCounter;
        private static string NextHash() =>
            (0x1000000000000000UL + (ulong)System.Threading.Interlocked.Increment(ref hashCounter))
                .ToString("x16", System.Globalization.CultureInfo.InvariantCulture);

        internal static FieldSpec Recording() => new FieldSpec(typeof(Recording))
            .NotPersisted(TrajectorySidecar,
                "Points", "OrbitSegments", "PartEvents", "FlagEvents", "SegmentEvents", "TrackSections")
            .NotPersisted(SnapshotSidecar, "VesselSnapshot", "GhostVisualSnapshot")
            .NotPersisted("folder membership lives in the save-wide FOLDERS node, by recording id "
                          + "(FolderMembershipTests round-trips it)", "RecordingGroups")
            .NotPersisted("index into the committed list, recomputed by every RecordingOptimizer pass",
                "LoopSyncParentIdx")
            .NotPersisted("position guess for RecordingStore.FindCommittedTreeOf, checked on every use",
                "CommittedTreePositionHint")
            .NotPersisted("dirty flag for the next OnSave sidecar write", "FilesDirty")
            .NotPersisted("transient mark for the next OnSave sidecar write: it deletes the given-away vessel file",
                "VesselSnapshotGivenAway")
            .NotPersisted("process-lifetime flag, see its declaration: lost on quit by design",
                "SidecarEpochAdvancePending")
            .NotPersisted(HydrationState,
                "SidecarVersionsResolved", "SidecarLoadFailed", "SidecarLoadFailureReason", "SidecarUnreadableKept",
                "SidecarUnreadableKeptPayloadSize",
                "SidecarUnreadableKeptCommittedCopy",
                "LoadedTrajectorySchemaGeneration", "LoadedTrajectoryMagicTag",
                "LoadedTrajectorySchemaCompatible", "LoadedTrajectorySchemaFailureReason",
                "VesselSnapshotHydrationFailed")
            .NotPersisted(DisplayCache,
                "SegmentBodyDisplayLabelCacheValid", "SegmentBodyDisplayLabelCache",
                "SegmentBodyDisplayLabelCachePointCount", "SegmentBodyDisplayLabelCacheTrackSectionCount",
                "SegmentBodyDisplayLabelCacheSegmentBodyName", "SegmentBodyDisplayLabelCacheStartBodyName",
                "SegmentBodyDisplayLabelCacheLastPointBodyName",
                "BodyTransitionSequenceCache", "BodyTransitionSequenceCachePointCount",
                "BodyTransitionSequenceCacheTrackSectionCount", "BodyTransitionSequenceCacheSegmentBodyName",
                "BodyTransitionSequenceCacheStartBodyName", "BodyTransitionSequenceCacheLastPointBodyName",
                "cachedPreReFlyAnchorRecordingSessionId", "cachedPreReFlyAnchorRecording",
                "CachedStats", "CachedStatsPointCount")
            .NotPersisted("playback-only coast bridges over unrecorded holes, rebuilt from the sections "
                + "on demand and never written (todo REWATCH-COAST-THROUGH-BODY)", "CoastBridgeCache")
            .NotPersisted("the bounds read from the recording's own lists, kept with their change counters and "
                + "compared on every read (todo FRAME-COST-MANY-RECORDINGS)", "boundsMemo")
            .NotPersisted("what a read view of a launch aimed again holds of its path, not set on a stored recording",
                "ViewPathKey", "ViewLeftOn")
            .NotPersisted("one-frame marker for the finalize that follows a committed-copy repair",
                "RestoredFromCommittedTreeThisFrame")
            .NotPersisted("names the recording a further ship's row is made from; the row is built, never stored",
                "ShipRowOf")
            .NotPersisted("how far a drawn row goes on past its recording; the row is built, never stored",
                "Tail")
            .NotPersisted("marks a transient serializer-only Recording, never a stored one",
                "IsDetachedSyntheticSnapshot")
            .NotPersisted(SpawnRetryState,
                "SpawnAttempts", "CollisionBlockCount", "SpawnAbandoned", "WalkbackExhausted",
                "DuplicateBlockerRecovered", "TerminalSpawnSafetyDeferred")
            .NotPersisted(SpawnSafetyVerdict,
                "TerminalSpawnSafetyReason", "TerminalSpawnSafetyDecisionUT", "TerminalSpawnNextAttemptUT",
                "TerminalSpawnSafetyAltitude", "TerminalSpawnSafetySafeAltitude",
                "TerminalSpawnSafetyPeriapsisAltitude", "TerminalSpawnSafetyApoapsisAltitude",
                "TerminalSpawnSafetyPressure")
            .NotPersisted("stop-time diagnostic distance, read only by log lines (MaxDistanceFromLaunch is the "
                + "persisted one)", "DistanceFromLaunch")
            .NotPersisted("scene-exit diagnostic, no decision reads it", "SceneExitSituation")
            .Derived("not written; re-derived on load as SpawnedVesselPersistentId != 0", "VesselSpawned")
            // The reader keeps a CannotSpawnSafely flag only for the durable spawn-death reason;
            // any other reason is dropped on load for re-evaluation (TerminalOrbitSpawnSafety.IsDurableRefusal).
            .Fill("TerminalSpawnSafetyReasonCode", () => TerminalOrbitSpawnSafety.ReasonSpawnedVesselDied)
            .Fill("PrecHash", () => NextHash())
            .Fill("VesselSnapshotHash", () => NextHash())
            .Fill("GhostSnapshotHash", () => NextHash())
            .Fill("cachedPreReFlyAnchorRecording", () => null)
            .Then(o =>
            {
                var rec = (Recording)o;
                // The save writes the RECORDED name under vesselName (ruling 10, 2026-12-07);
                // the display VesselName is re-derived from the name store after a load, so a
                // record whose display name differs reads back with the recorded one.
                rec.VesselName = rec.RecordedVesselName;
                // SupersedeTargetId is kept on load only on a NotCommitted provisional.
                rec.MergeState = MergeState.NotCommitted;
                // The PRE_REFLY_ANCHOR node is written only for the snapshot's own session.
                rec.PreReFlyAnchorSessionId = "anchor-session-" + rec.RecordingId;
                // terminalPredicted is kept only beside a Destroyed ending.
                if (rec.TerminalPredicted)
                    rec.TerminalStateValue = TerminalState.Destroyed;
                // groundScanEnd is kept only beside a predicted Orbiting ending, which cannot
                // share this record with the Destroyed-only markers; its round trip is pinned
                // by GroundScanEndOrbitTests.Codec_RoundTripsTheMarkerSparse.
                rec.GroundScanEndOrbit = false;
                CanonicalizeRouteProof(rec);
            });

        internal static FieldSpec StartDockedSeamHalf() => new FieldSpec(typeof(StartDockedSeamHalf))
            .NotPersisted("capture-time working data consumed by the bind in the same session "
                + "(RouteProofCodec.SerializeOriginProof)",
                "PartPersistentIds", "StartResources", "StartInventory");

        // The reader recomputes each item's kind key from its STOREDPART snapshot, merges
        // items of one kind and sorts by kind (VesselSnapshotOps.NormalizeLoadedInventoryPayloadItems),
        // so a filled item carries a distinct part name and its own kind key, and every filled
        // list is put in kind order (CanonicalizeInventory) before it is saved.
        internal static FieldSpec InventoryPayloadItem() => new FieldSpec(typeof(InventoryPayloadItem))
            .Fill("StoredPartSnapshot", () =>
            {
                var node = new ConfigNode("STOREDPART");
                node.AddValue("partName", "storedPart" + System.Threading.Interlocked.Increment(ref hashCounter));
                return node;
            })
            .Then(o =>
            {
                var item = (InventoryPayloadItem)o;
                item.IdentityHash = VesselSnapshotOps.ComputeInventoryPayloadKindKey(item.StoredPartSnapshot);
            });

        internal static void CanonicalizeInventory(List<InventoryPayloadItem> items)
        {
            items?.Sort((a, b) => string.CompareOrdinal(a?.IdentityHash ?? "", b?.IdentityHash ?? ""));
        }

        internal static void CanonicalizeRouteProof(Recording rec)
        {
            if (rec.RouteOriginProof != null)
            {
                CanonicalizeInventory(rec.RouteOriginProof.StartTransportInventory);
                CanonicalizeInventory(rec.RouteOriginProof.EndTransportInventory);
            }
            if (rec.RouteConnectionWindows != null)
            {
                foreach (RouteConnectionWindow w in rec.RouteConnectionWindows)
                {
                    if (w == null) continue;
                    CanonicalizeInventory(w.DockTransportInventory);
                    CanonicalizeInventory(w.UndockTransportInventory);
                    CanonicalizeInventory(w.DockEndpointInventory);
                    CanonicalizeInventory(w.UndockEndpointInventory);
                }
            }
        }

        /// <summary>
        /// The PRE_REFLY_ANCHOR lists are encoded by TrajectoryTextSidecarCodec, whose element
        /// layout (and its constraints, such as checkpoints only on OrbitalCheckpoint sections)
        /// is covered by the trajectory sidecar round-trip. Passing the written lists through
        /// that codec on their own isolates what this suite owns: that the RECORDING node carries
        /// the anchor lists to the codec and back.
        /// </summary>
        internal static void NormalizeAnchorThroughTrajectoryCodec(Recording rec)
        {
            var temp = new Recording
            {
                Points = rec.PreReFlyAnchorPoints ?? new List<TrajectoryPoint>(),
                OrbitSegments = rec.PreReFlyAnchorOrbitSegments ?? new List<OrbitSegment>(),
                TrackSections = rec.PreReFlyAnchorTrackSections ?? new List<TrackSection>(),
            };
            var node = new ConfigNode("PRE_REFLY_ANCHOR");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, temp);
            var back = new Recording { RecordingFormatVersion = rec.RecordingFormatVersion };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, back);
            rec.PreReFlyAnchorPoints = back.Points;
            rec.PreReFlyAnchorOrbitSegments = back.OrbitSegments;
            rec.PreReFlyAnchorTrackSections = back.TrackSections;
        }

        // A filled move is a readable one: Raw holds only a MOVE node this build cannot read,
        // and its verbatim write-back is pinned by ScienceDataMoveTests'
        // AMoveWithAFutureCause_SurvivesLoadAndSaveByteEqual.
        internal static FieldSpec ScienceDataMoveSpec() => new FieldSpec(typeof(ScienceDataMove))
            .Fill("Raw", () => null);

        // Likewise: CrewSeatingTests pins a held LAYOUT node.
        internal static FieldSpec CrewSeatingSpec() => new FieldSpec(typeof(CrewSeating))
            .Fill("Raw", () => null);

        // Likewise: CrewTakenOutTests pins a held KERBAL node.
        internal static FieldSpec CrewTakenOutSpec() => new FieldSpec(typeof(CrewTakenOut))
            .Fill("Raw", () => null);

        // The name of a kind this build does not know: FlightNotesTests pins that such a note stays.
        internal static FieldSpec FlightNoteSpec() => new FieldSpec(typeof(FlightNote))
            .Fill("KindName", () => null);

        internal static FieldSpec[] All() => new[]
        {
            Recording(), StartDockedSeamHalf(), InventoryPayloadItem(), ScienceDataMoveSpec(), CrewSeatingSpec(),
            CrewTakenOutSpec(), FlightNoteSpec(),
        };
    }

    /// <summary>
    /// Field-level save/load round-trip of a <see cref="Recording"/>'s RECORDING node metadata
    /// (the codec, its manifest and route-proof sub-codecs, the RecordingStore forwarders and
    /// <see cref="SurfacePosition"/>). Runs under a comma-decimal culture so a culture-sensitive
    /// number format reds too.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(RecordingTreeRecordCodec))]
    [SaveRoundTripCovers(typeof(RecordingManifestCodec))]
    [SaveRoundTripCovers(typeof(RouteProofCodec))]
    [SaveRoundTripCovers(typeof(DeltaVSnapshotCodec))]
    [SaveRoundTripCovers(typeof(ScienceDataMoveCodec))]
    [SaveRoundTripCovers(typeof(CrewSeatingCodec))]
    [SaveRoundTripCovers(typeof(CrewTakenOutCodec))]
    [SaveRoundTripCovers(typeof(FlightNotesCodec))]
    [SaveRoundTripCovers(typeof(RecordingStore))]
    [SaveRoundTripCovers(typeof(SurfacePosition))]
    [SaveRoundTripCovers(typeof(StandingShipNotes))]
    public class RecordingSaveRoundTripTests : IDisposable
    {
        public RecordingSaveRoundTripTests()
        {
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
        }

        private static Recording SaveAndLoad(Recording written, out ConfigNode node)
        {
            node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, written);
            var read = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, read);
            return read;
        }

        [Fact]
        public void Recording_EveryMetadataFieldSurvivesSaveAndLoad()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(RecordingMetadataSpecs.All());
                var written = rt.Build<Recording>();
                Recording read = SaveAndLoad(written, out _);
                RecordingMetadataSpecs.NormalizeAnchorThroughTrajectoryCodec(written);

                var problems = rt.Diff(written, read, "Recording");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("Recording", problems));
            });
        }

        [Fact]
        public void Recording_SchemaStampsAreTheCurrentOnes()
        {
            var rt = new FieldRoundTrip(RecordingMetadataSpecs.All());
            var written = rt.Build<Recording>();
            Recording read = SaveAndLoad(written, out _);
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, read.RecordingFormatVersion);
            Assert.Equal(RecordingStore.CurrentRecordingSchemaGeneration, read.RecordingSchemaGeneration);
        }

        [Fact]
        public void RecordingStoreForwarders_RoundTripTheirSubset()
        {
            // The RecordingStore Serialize*/Deserialize* helpers forward the manifests and the
            // route proof to their codecs; drive them directly, in the order the RECORDING node
            // writes them, and diff exactly the fields they own.
            string[] owned =
            {
                "CrewEndStates", "StartResources", "EndResources", "StartInventory", "EndInventory",
                "StartCrew", "EndCrew", "TransferTargetVesselPid", "TransferKind",
                "RouteConnectionWindows", "RouteOriginProof", "RouteRunManifest", "RunManifestVoided",
                "RouteHarvestWindows",
            };
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(RecordingMetadataSpecs.All());
                var written = rt.Build<Recording>();
                var node = new ConfigNode("RECORDING");
                RecordingManifestCodec.SerializeCrewEndStates(node, written);
                RecordingManifestCodec.SerializeResourceManifest(node, written);
                RecordingManifestCodec.SerializeInventoryManifest(node, written);
                RecordingManifestCodec.SerializeCrewManifest(node, written);
                RouteProofCodec.SerializeRouteProofMetadata(node, written);

                var read = new Recording();
                RecordingManifestCodec.DeserializeCrewEndStates(node, read);
                RecordingManifestCodec.DeserializeResourceManifest(node, read);
                RecordingManifestCodec.DeserializeInventoryManifest(node, read);
                RecordingManifestCodec.DeserializeCrewManifest(node, read);
                RouteProofCodec.DeserializeRouteProofMetadata(node, read);

                var problems = new List<string>();
                var matched = new List<string>();
                foreach (var f in FieldRoundTrip.GetFields(typeof(Recording)))
                {
                    string name = FieldRoundTrip.LogicalName(f);
                    if (!owned.Contains(name)) continue;
                    matched.Add(name);
                    problems.AddRange(rt.Diff(f.GetValue(written), f.GetValue(read), "Recording." + name));
                }
                // An owned name that is no longer a field would drop out of the diff unseen.
                Assert.Equal(owned.OrderBy(n => n, StringComparer.Ordinal), matched.OrderBy(n => n, StringComparer.Ordinal));
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("RecordingStore forwarders", problems));
            });
        }

        [Fact]
        public void SurfacePosition_EveryFieldSurvivesSaveAndLoad()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(new FieldSpec[0]);
                var written = rt.Build<SurfacePosition>();
                var node = new ConfigNode("SURFACE_POSITION");
                SurfacePosition.SaveInto(node, written);
                SurfacePosition read = SurfacePosition.LoadFrom(node);

                var problems = rt.Diff(written, read, "SurfacePosition");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("SurfacePosition", problems));
            });
        }

        [Fact]
        public void StandingShipNotes_EveryFieldSurvivesSaveAndLoad()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(new FieldSpec[0]);
                var written = new List<StandingShipNote> { rt.Build<StandingShipNote>(), rt.Build<StandingShipNote>() };
                // The filler stops at some depth: the module keys at the bottom must be filled.
                Assert.All(written, n => Assert.All(n.pose, p => Assert.All(p.values,
                    v => Assert.False(string.IsNullOrEmpty(v.Key) || string.IsNullOrEmpty(v.Value)))));
                var node = new ConfigNode("SURFACE_POSITION");
                StandingShipNotes.SaveInto(node, written);
                List<StandingShipNote> read = StandingShipNotes.LoadFrom(node);

                var problems = rt.Diff(written, read, "StandingShipNotes");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("StandingShipNotes", problems));
            });
        }

        [Fact]
        public void RecordingSpec_ListsOnlyRealFields()
        {
            // FieldSpec construction throws on a name that is not a field; building every spec
            // proves no entry went stale after a rename.
            Assert.NotEmpty(RecordingMetadataSpecs.All());
        }

        [Fact]
        public void Harness_DetectsARecordingFieldTheCodecDrops()
        {
            // Proves the gate can fail: a RECORDING node missing a key the codec writes must
            // report that field.
            var rt = new FieldRoundTrip(RecordingMetadataSpecs.All());
            var written = rt.Build<Recording>();
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, written);
            Assert.True(node.HasValue("evaCrewName"));
            node.RemoveValue("evaCrewName");
            var read = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, read);

            var problems = rt.Diff(written, read, "Recording");
            Assert.Contains(problems, p => p.StartsWith("Recording.EvaCrewName:", StringComparison.Ordinal));
        }
    }
}
