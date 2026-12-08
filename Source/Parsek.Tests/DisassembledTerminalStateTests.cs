using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// P14 - the Disassembled terminal state: a vessel stock removes because a kerbal
    /// pocketed one of its parts during EVA construction (its last part, or a leaf of a
    /// multi-part loose vessel, whose other parts stock deletes with it).
    ///
    /// <para>Headless-proven only. There is no live driver: kRPC exposes no EVA
    /// construction API, so no harness mission can pick a part up. Every cell here
    /// drives the pure decision, the guard, the log formatter or a consumer directly;
    /// the one thing they cannot witness is KSP actually raising
    /// <c>onVesselWillDestroy</c> from <c>EVAConstructionModeEditor.PickupPart</c>,
    /// which was established by decompiling KSP 1.12.5 (see
    /// <see cref="VesselDisassemblyClassifier"/>'s contract comment).</para>
    /// </summary>
    [Collection("Sequential")]
    public class DisassembledTerminalStateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DisassembledTerminalStateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------
        // The pure classifier: every branch.
        // ---------------------------------------------------------------

        [Fact]
        public void ClassifyVesselDeath_AllConjunctsTrue_IsDisassembled()
        {
            Assert.Equal(
                VesselDeathKind.Disassembled,
                VesselDisassemblyClassifier.ClassifyVesselDeath(
                    evaConstructionModeOpen: true,
                    partCount: 1,
                    pickedPartIndex: 0,
                    crewCount: 0));
        }

        // SEALED-FATE-RULINGS-2026-11-30 (multi-part pick-up): a kerbal holding a part
        // clicks a childless leaf of a multi-part Debris vessel; the held part drops and
        // PickupPartInput picks the leaf up in the same frame, and stock's PickupPart
        // kills the WHOLE vessel. Same witness, any part count: a pocket, not a crash.
        [Theory]
        [InlineData(3, 2)]
        [InlineData(3, 0)]
        [InlineData(12, 7)]
        public void ClassifyVesselDeath_MultiPartVessel_PickedLeaf_IsDisassembled(
            int partCount, int pickedIndex)
        {
            Assert.Equal(
                VesselDeathKind.Disassembled,
                VesselDisassemblyClassifier.ClassifyVesselDeath(
                    evaConstructionModeOpen: true,
                    partCount: partCount,
                    pickedPartIndex: pickedIndex,
                    crewCount: 0));
        }

        [Theory]
        // Mode closed: a crash that happens to coincide with a held cargo part.
        [InlineData(false, 1, 0, 0)]
        [InlineData(false, 3, 1, 0)]
        // No part of the dying vessel built the held cargo part: an ordinary destruction
        // (a crash, a collision) while the construction panel is open, one part or many.
        [InlineData(true, 1, -1, 0)]
        [InlineData(true, 4, -1, 0)]
        // An index outside the vessel's parts is no witness.
        [InlineData(true, 0, 0, 0)]
        [InlineData(true, 2, 2, 0)]
        // Crew aboard: stock kills it with the vessel, a loss (the picked part itself is
        // never crewed, CanPartBeEdited).
        [InlineData(true, 3, 1, 1)]
        [InlineData(true, 1, 0, 2)]
        [InlineData(false, 0, -1, 0)]
        public void ClassifyVesselDeath_AnyConjunctFalse_IsDestroyed(
            bool modeOpen, int partCount, int pickedIndex, int crewCount)
        {
            Assert.Equal(
                VesselDeathKind.Destroyed,
                VesselDisassemblyClassifier.ClassifyVesselDeath(
                    modeOpen, partCount, pickedIndex, crewCount));
        }

        [Fact]
        public void ClassifyVesselDeath_EvidenceOverload_AgreesWithPrimitiveOverload()
        {
            var evidence = new VesselDeathEvidence
            {
                EvaConstructionModeOpen = true,
                PartCount = 3,
                HasPickedPart = true,
                PickedPartIndex = 2,
            };
            Assert.Equal(
                VesselDeathKind.Disassembled,
                VesselDisassemblyClassifier.ClassifyVesselDeath(evidence));

            evidence.CrewCount = 1;
            Assert.Equal(
                VesselDeathKind.Destroyed,
                VesselDisassemblyClassifier.ClassifyVesselDeath(evidence));

            // HasPickedPart false: the index is ignored, even a default 0.
            evidence.CrewCount = 0;
            evidence.HasPickedPart = false;
            evidence.PickedPartIndex = 0;
            Assert.Equal(
                VesselDeathKind.Destroyed,
                VesselDisassemblyClassifier.ClassifyVesselDeath(evidence));
        }

        [Fact]
        public void ClassifyVesselDeath_DefaultEvidence_IsDestroyed()
        {
            var evidence = new VesselDeathEvidence
            {
                EvaConstructionModeOpen = true,
                PartCount = 2,
            };
            Assert.Equal(
                VesselDeathKind.Destroyed,
                VesselDisassemblyClassifier.ClassifyVesselDeath(evidence));
        }

        // ---------------------------------------------------------------
        // The witness search (stand-in objects for Part and the held cargo part).
        // ---------------------------------------------------------------

        private sealed class FakePart
        {
            public object SnapshotPartRef;
        }

        private static int FindPicked(FakePart[] parts, object cargo)
        {
            return VesselDisassemblyClassifier.FindPickedPartIndex(
                parts.Length,
                i => parts[i],
                i => parts[i] != null ? parts[i].SnapshotPartRef : null,
                cargo);
        }

        private static FakePart[] LivePartsReferringToThemselves(int count)
        {
            var parts = new FakePart[count];
            for (int i = 0; i < count; i++)
            {
                parts[i] = new FakePart();
                parts[i].SnapshotPartRef = parts[i];
            }
            return parts;
        }

        [Fact]
        public void FindPickedPartIndex_PickupOfALeaf_FindsTheLeaf()
        {
            // PickupPart: the leaf's fresh snapshot built the held cargo part.
            var parts = LivePartsReferringToThemselves(4);
            var cargo = new object();
            parts[3].SnapshotPartRef = cargo;
            Assert.Equal(3, FindPicked(parts, cargo));
        }

        [Fact]
        public void FindPickedPartIndex_CrashWhileHoldingAnInventoryPart_FindsNothing()
        {
            // The held part was built from the inventory's stored snapshot, which no live
            // part of the crashing vessel carries.
            var parts = LivePartsReferringToThemselves(5);
            Assert.Equal(-1, FindPicked(parts, new object()));
        }

        [Fact]
        public void FindPickedPartIndex_HeldPartIsAPartOfTheVessel_IsNoWitness()
        {
            // A detached part held as cargo IS the part (its snapshot refers to itself).
            // Part.disconnect takes it out of the vessel's parts, and even if it were still
            // listed it is not the pickup's fresh copy.
            var parts = LivePartsReferringToThemselves(3);
            Assert.Equal(-1, FindPicked(parts, parts[1]));
        }

        [Fact]
        public void FindPickedPartIndex_NoHeldPartOrNoSnapshots_FindsNothing()
        {
            var parts = new[] { new FakePart(), new FakePart(), null };
            Assert.Equal(-1, FindPicked(parts, null));
            Assert.Equal(-1, FindPicked(parts, new object()));
            Assert.Equal(-1, VesselDisassemblyClassifier.FindPickedPartIndex(
                2, null, i => null, new object()));
        }

        [Fact]
        public void PocketLogReason_NamesAMultiPartRemoval()
        {
            Assert.Equal("last-part-stored", VesselDisassemblyClassifier.PocketLogReason(1));
            Assert.Equal("part-stored-vessel-removed", VesselDisassemblyClassifier.PocketLogReason(3));
        }

        [Fact]
        public void ClassifyLiveVesselDeath_NullVessel_FailsClosedToDestroyed()
        {
            VesselDeathEvidence evidence;
            Assert.Equal(
                VesselDeathKind.Destroyed,
                VesselDisassemblyClassifier.ClassifyLiveVesselDeath(null, out evidence));
            Assert.False(evidence.EvaConstructionModeOpen);
            Assert.Equal(0, evidence.PartCount);
            Assert.False(evidence.HasPickedPart);
        }

        [Fact]
        public void TheLiveSeams_ReadThePickedPart_NotTheFirstPart()
        {
            string terminal = ReadSource("Controllers/ParsekFlight.TerminalEvents.cs");
            Assert.Contains("VesselDisassemblyClassifier.PocketLogReason(evidence.PartCount)", terminal);
            string seam = ReadSource("Controllers/ParsekFlightSurfaceCapture.cs");
            Assert.Contains("v.parts[evidence.PickedPartIndex]", seam);
            Assert.DoesNotContain("v.parts.Count > 0 ? v.parts[0] : null", seam);
        }

        private static string ReadSource(string fileName)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = System.IO.Path.Combine(dir, "Source", "Parsek", fileName);
                if (System.IO.File.Exists(candidate))
                    return System.IO.File.ReadAllText(candidate);
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            throw new System.IO.FileNotFoundException(fileName + " not found above " +
                AppDomain.CurrentDomain.BaseDirectory);
        }

        // ---------------------------------------------------------------
        // The stamp guard.
        // ---------------------------------------------------------------

        [Fact]
        public void ShouldStampDisassembledTerminal_DisassembledAndUnstamped_True()
        {
            var rec = new Recording { RecordingId = "rec-pocket" };
            Assert.True(ParsekFlight.ShouldStampDisassembledTerminal(
                VesselDeathKind.Disassembled, rec));
        }

        [Fact]
        public void ShouldStampDisassembledTerminal_OrdinaryDestruction_False()
        {
            var rec = new Recording { RecordingId = "rec-crash" };
            Assert.False(ParsekFlight.ShouldStampDisassembledTerminal(
                VesselDeathKind.Destroyed, rec));
        }

        [Fact]
        public void ShouldStampDisassembledTerminal_NullRecording_False()
        {
            Assert.False(ParsekFlight.ShouldStampDisassembledTerminal(
                VesselDeathKind.Disassembled, null));
        }

        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Disassembled)]
        public void ShouldStampDisassembledTerminal_AlreadyStamped_False(TerminalState existing)
        {
            // The pocket seam is a first-writer, never an override: a recording sealed
            // out of band (identity loss, an earlier destruction) keeps its verdict,
            // and re-running the seam on an already-Disassembled recording is a no-op.
            var rec = new Recording
            {
                RecordingId = "rec-sealed",
                TerminalStateValue = existing,
            };
            Assert.False(ParsekFlight.ShouldStampDisassembledTerminal(
                VesselDeathKind.Disassembled, rec));
        }

        [Fact]
        public void ApplyDisassembledTerminal_StampsTerminalAndEndUT_ButNotVesselDestroyed()
        {
            // The write-set is load-bearing. VesselDestroyed MUST stay false: the seam
            // runs BEFORE BackgroundRecorder.OnBackgroundVesselWillDestroy, whose
            // already-destroyed short circuit keys on that bool and takes a branch
            // (RetireDestroyedBackgroundEntry) that drops loadedStates WITHOUT
            // flushing the accumulated TrackSections, skips the persist, and drains
            // the BackgroundMap so DeferredDestructionCheck never runs. Setting the
            // flag here costs the pocketed debris its frames.
            var rec = new Recording { RecordingId = "rec-pocket" };
            Assert.False(rec.VesselDestroyed);

            ParsekFlight.ApplyDisassembledTerminal(rec, 1234.5);

            Assert.Equal(TerminalState.Disassembled, rec.TerminalStateValue);
            Assert.Equal(1234.5, rec.ExplicitEndUT);
            Assert.False(rec.VesselDestroyed);
        }

        [Fact]
        public void ApplyDisassembledTerminal_NullRecording_DoesNotThrow()
        {
            ParsekFlight.ApplyDisassembledTerminal(null, 0.0);
        }

        // ---------------------------------------------------------------
        // The log line: grep-stable tokens, invariant formatting.
        // ---------------------------------------------------------------

        [Fact]
        public void FormatDisassembledTerminalLog_CarriesTheGrepStableTokens()
        {
            string line = ParsekFlight.FormatDisassembledTerminalLog(
                "Booster Debris", 4211u, 1, "rec-pocket", 1500.25);

            Assert.Contains("Recording terminal: kind=Disassembled", line);
            Assert.Contains("reason=last-part-stored", line);
            Assert.Contains("vessel='Booster Debris'", line);
            Assert.Contains("pid=4211", line);
            Assert.Contains("parts=1", line);
            Assert.Contains("rec=rec-pocket", line);
            Assert.Contains("ut=1500.250", line);
        }

        [Fact]
        public void FormatDisassembledTerminalLog_NullNames_RenderPlaceholders()
        {
            string line = ParsekFlight.FormatDisassembledTerminalLog(null, 7u, 1, null, 0.0);
            Assert.Contains("vessel='(null)'", line);
            Assert.Contains("rec=(null)", line);
        }

        [Fact]
        public void FormatDisassembledTerminalLog_IsInvariantUnderACommaCulture()
        {
            // Proves the site is invariant (this test reads the string, so the
            // production formatter must not depend on the OS culture).
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = ParsekFlight.FormatDisassembledTerminalLog(
                    "Probe", 1u, 1, "rec", 12.5);
                Assert.Contains("ut=12.500", line);
                Assert.DoesNotContain("ut=12,500", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ---------------------------------------------------------------
        // Serialization: the codec round trip and the (unmoved) schema gate.
        // ---------------------------------------------------------------

        [Fact]
        public void Codec_RoundTripsDisassembledTerminal()
        {
            var rec = new Recording
            {
                RecordingId = "rec-pocket",
                VesselName = "Dropped Girder",
                TerminalStateValue = TerminalState.Disassembled,
                VesselDestroyed = true,
                ExplicitEndUT = 4242.0,
            };

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            // The wire form is the NUMERIC enum value, which is what saveparse.py's
            // TERMINAL_STATE_NAMES indexes.
            Assert.Equal("8", node.GetValue("terminalState"));

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);
            Assert.Equal(TerminalState.Disassembled, restored.TerminalStateValue);
        }

        [Fact]
        public void SchemaGeneration_StaysAtFour_AdditiveEnumMemberIsNotASchemaChange()
        {
            // The operator's 2026-09-06 ruling: appending an enum member renames no
            // key, adds no field and changes no binary layout, so it is NOT a schema
            // change. Generation 5 stays reserved for the co-op shape change.
            Assert.Equal(4, RecordingStore.CurrentRecordingSchemaGeneration);
            Assert.Equal(1, RecordingStore.CurrentRecordingFormatVersion);

            string reason;
            Assert.True(RecordingStore.IsRecordingSchemaCompatible(1, 4, out reason));
            Assert.Null(reason);

            Assert.False(RecordingStore.IsRecordingSchemaCompatible(1, 3, out reason));
            Assert.Equal("generation-older", reason);

            Assert.False(RecordingStore.IsRecordingSchemaCompatible(1, 5, out reason));
            Assert.Equal("generation-newer", reason);
        }

        // ---------------------------------------------------------------
        // Consumers.
        // ---------------------------------------------------------------

        [Fact]
        public void TerminalKindClassifier_Disassembled_IsLandedNotCrashed()
        {
            // Landed => the supersede commit seals Immutable. Crashed would keep the
            // slot rewindable, which is wrong: nothing continues after a pocket.
            var rec = new Recording
            {
                RecordingId = "rec-pocket",
                TerminalStateValue = TerminalState.Disassembled,
            };
            Assert.Equal(TerminalKind.Landed, TerminalKindClassifier.Classify(rec));
        }

        [Fact]
        public void RecordingTree_DisassembledLeaf_IsNotSpawnableAndIsTerminal()
        {
            var rec = new Recording
            {
                RecordingId = "rec-pocket",
                TerminalStateValue = TerminalState.Disassembled,
                VesselSnapshot = new ConfigNode("VESSEL"),
            };
            Assert.False(RecordingTree.IsSpawnableLeaf(rec));

            var recordings = new Dictionary<string, Recording> { { "rec-pocket", rec } };
            Assert.True(RecordingTree.AreAllLeavesTerminal(
                recordings, activeRecordingId: null, activeVesselDestroyed: false));
        }

        [Fact]
        public void GhostPlaybackLogic_DisassembledIsNotSpawnable()
        {
            Assert.False(GhostPlaybackLogic.IsSpawnableTerminal(TerminalState.Disassembled));
        }

        [Fact]
        public void GhostChainWalker_DisassembledLeaf_TreeIsFullyTerminated()
        {
            var tree = new RecordingTree
            {
                Id = "tree-pocket",
                Recordings = new Dictionary<string, Recording>
                {
                    {
                        "rec-pocket",
                        new Recording
                        {
                            RecordingId = "rec-pocket",
                            TerminalStateValue = TerminalState.Disassembled,
                        }
                    },
                },
            };
            Assert.True(GhostChainWalker.IsTreeFullyTerminated(tree));
        }

        [Fact]
        public void MissionRowWording_Disassembled_ReadsAsAnEndingNotALoss()
        {
            // MissionCompositionBuilder.TerminalName is the single source for the
            // Missions tab header word, the flattened per-vessel rows (their EndEvent),
            // the event digest verb and the route status cell.
            Assert.Equal(
                "Disassembled",
                MissionCompositionBuilder.TerminalName(TerminalState.Disassembled));
            Assert.Equal(
                "Disassembled",
                TimelineEntryDisplay.FormatTerminalState(TerminalState.Disassembled));
        }

        [Fact]
        public void RecordingsTable_EndPosition_RendersDisassembledWithBody()
        {
            var rec = new Recording
            {
                RecordingId = "rec-pocket",
                TerminalStateValue = TerminalState.Disassembled,
                StartBodyName = "Minmus",
            };
            Assert.Equal("Disassembled, Minmus", RecordingsTableFormatters.FormatEndPosition(rec));

            var noBody = new Recording
            {
                RecordingId = "rec-pocket-2",
                TerminalStateValue = TerminalState.Disassembled,
            };
            Assert.Equal("Disassembled", RecordingsTableFormatters.FormatEndPosition(noBody));
        }

        [Fact]
        public void Ledger_Disassembled_ProducesNoRecoveryEarning()
        {
            // A pocket is NOT a recovery: no funds, no science, no reputation. The
            // recovery correlator keys strictly on TerminalState.Recovered, so the
            // funds delta sitting in the points must stay unclaimed.
            var rec = new Recording
            {
                RecordingId = "rec-disassembled-ledger",
                PreLaunchFunds = 50000.0,
                TerminalStateValue = TerminalState.Disassembled,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, funds = 40000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 200.0, funds = 48500.0 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var actions = LedgerOrchestrator.CreateVesselCostActions(
                "rec-disassembled-ledger", 100.0, 200.0);

            Assert.DoesNotContain(actions, a =>
                a.Type == GameActionType.FundsEarning
                && a.FundsSource == FundsEarningSource.Recovery);
            // The build cost is orthogonal and still recorded, so the assertion above
            // is not passing merely because the whole action list is empty.
            Assert.Contains(actions, a => a.Type == GameActionType.FundsSpending);
        }

        [Fact]
        public void ResurrectionEligibility_Disassembled_IsNotARecoveryAnchor()
        {
            // The recovery-evidence reads (ReFlyInvokeHold, RecoveredRecordingEvidence) are
            // the second place a terminal state can be mistaken for a recovery. They accept
            // a post-commit recovery row only on a terminal that left the vessel in the
            // world, which Disassembled is not.
            Assert.False(ResurrectionRetirementEligibility.VesselOutlivedTerminal(
                TerminalState.Disassembled));
        }

        // ---------------------------------------------------------------
        // Terminal-event overwrite: Disassembled is final.
        // ---------------------------------------------------------------

        [Fact]
        public void CanOverwriteTerminalState_DisassembledBlocksEveryIncomingState()
        {
            // The three final verdicts refuse every incoming state.
            foreach (TerminalState incoming in Enum.GetValues(typeof(TerminalState)))
            {
                Assert.False(ParsekScenario.CanOverwriteTerminalState(
                    TerminalState.Disassembled, incoming));
            }

            // And the situation-based states still yield, so the guard added for
            // Disassembled did not turn the whole predicate into "never overwrite".
            Assert.True(ParsekScenario.CanOverwriteTerminalState(
                TerminalState.Landed, TerminalState.Recovered));
            Assert.True(ParsekScenario.CanOverwriteTerminalState(
                null, TerminalState.Recovered));
        }

        [Fact]
        public void UpdateRecordingsForTerminalEvent_SameNameRecovery_LeavesDisassembledAndItsSnapshot()
        {
            // UpdateRecordingsForTerminalEvent walks the PENDING tree matching by
            // vessel NAME alone, and a pocketed part keeps the name of the craft it
            // came off. Without the guard, recovering any live vessel with that name
            // would rewrite the verdict to Recovered AND null the VesselSnapshot -
            // and Recovered is what the ledger's recovery correlator keys on.
            var snapshot = new ConfigNode("VESSEL");
            var pocketed = new Recording
            {
                RecordingId = "rec-pocket",
                VesselName = "Girder Debris",
                TerminalStateValue = TerminalState.Disassembled,
                ExplicitEndUT = 900.0,
                VesselSnapshot = snapshot,
            };
            var tree = new RecordingTree
            {
                Id = "tree-pocket",
                TreeName = "tree-pocket",
                RootRecordingId = "rec-pocket",
                ActiveRecordingId = "rec-pocket",
            };
            tree.Recordings["rec-pocket"] = pocketed;
            PendingTreeSlot.StashPendingTree(tree);

            bool updated = ParsekScenario.UpdateRecordingsForTerminalEvent(
                "Girder Debris", TerminalState.Recovered, 1800.0);

            Assert.False(updated);
            Assert.Equal(TerminalState.Disassembled, pocketed.TerminalStateValue);
            Assert.Equal(900.0, pocketed.ExplicitEndUT);
            Assert.Same(snapshot, pocketed.VesselSnapshot);
        }

        [Fact]
        public void UpdateRecordingsForTerminalEvent_SameNameRecovery_StillClaimsAnUnstampedSibling()
        {
            // Negative control for the cell above: the walk is unchanged for a
            // recording that has NOT been pocketed, so the guard is scoped to the
            // Disassembled verdict rather than to the name match.
            var live = new Recording
            {
                RecordingId = "rec-live",
                VesselName = "Girder Debris",
                VesselSnapshot = new ConfigNode("VESSEL"),
            };
            var tree = new RecordingTree
            {
                Id = "tree-live",
                TreeName = "tree-live",
                RootRecordingId = "rec-live",
                ActiveRecordingId = "rec-live",
            };
            tree.Recordings["rec-live"] = live;
            PendingTreeSlot.StashPendingTree(tree);

            bool updated = ParsekScenario.UpdateRecordingsForTerminalEvent(
                "Girder Debris", TerminalState.Recovered, 1800.0);

            Assert.True(updated);
            Assert.Equal(TerminalState.Recovered, live.TerminalStateValue);
            Assert.Null(live.VesselSnapshot);
        }

        // ---------------------------------------------------------------
        // The background-destroy path, driven rather than asserted.
        // ---------------------------------------------------------------

        [Fact]
        public void IsBackgroundRecordingDestroyed_DisassembledRecording_IsFalse()
        {
            // The whole reason ApplyDisassembledTerminal leaves VesselDestroyed false:
            // this guard is what every BG entrypoint consults, and a true answer takes
            // the retirement branch that drops loadedStates WITHOUT flushing the
            // accumulated TrackSections. Drive the predicate itself, not the field.
            var pocketed = new Recording
            {
                RecordingId = "rec-pocket",
                TerminalStateValue = TerminalState.Disassembled,
            };
            var crashed = new Recording
            {
                RecordingId = "rec-crash",
                TerminalStateValue = TerminalState.Destroyed,
                VesselDestroyed = true,
            };
            var tree = new RecordingTree { Id = "tree-bg", TreeName = "tree-bg" };
            tree.Recordings["rec-pocket"] = pocketed;
            tree.Recordings["rec-crash"] = crashed;

            var bg = new BackgroundRecorder(tree);

            Assert.False(bg.IsBackgroundRecordingDestroyed("rec-pocket"));
            // Contrast: an ordinary destruction DOES trip the guard, so the assertion
            // above is not passing because the predicate is inert here.
            Assert.True(bg.IsBackgroundRecordingDestroyed("rec-crash"));
        }

        [Theory]
        // (isPhantomCrash, disassembled, hasBackgroundRecorder) -> cache applies?
        [InlineData(false, false, true, true)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(false, false, false, false)]
        public void ShouldApplyFinalizationCacheOnDeferredDestruction_SkipsThePocket(
            bool isPhantomCrash, bool disassembled, bool hasBackgroundRecorder, bool expected)
        {
            // The finalization cache for a pocketed pid holds Destroyed (the background
            // destroy refresh cannot know why the vessel died), so applying it would
            // replace the verdict stamped at the synchronous seam.
            Assert.Equal(expected, ParsekFlight.ShouldApplyFinalizationCacheOnDeferredDestruction(
                isPhantomCrash, disassembled, hasBackgroundRecorder));
        }

        [Theory]
        // (isPhantomCrash, disassembled, cacheApplied) -> ApplyTerminalDestruction runs?
        [InlineData(false, false, false, true)]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(false, false, true, false)]
        public void ShouldApplyTerminalDestructionOnDeferredDestruction_SkipsThePocket(
            bool isPhantomCrash, bool disassembled, bool cacheApplied, bool expected)
        {
            // ApplyTerminalDestruction stamps Destroyed and sets VesselDestroyed, so
            // reaching it for a pocket would undo BOTH halves of the stamp's contract.
            Assert.Equal(expected, ParsekFlight.ShouldApplyTerminalDestructionOnDeferredDestruction(
                isPhantomCrash, disassembled, cacheApplied));
        }

        // ---------------------------------------------------------------
        // Single-point debris pruning.
        // ---------------------------------------------------------------

        [Fact]
        public void IsSinglePointDebrisLeaf_DisassembledOneSampleDebris_IsAStub()
        {
            // The shape the pocket produces most often: a DroppedPart vessel picked
            // back up shortly after it was dropped, leaving one sample and nothing
            // else. It is a stub exactly as a Landed or Destroyed one-sample leaf is.
            var rec = new Recording
            {
                RecordingId = "rec-pocket",
                IsDebris = true,
                TerminalStateValue = TerminalState.Disassembled,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 500.0 });

            Assert.True(ParsekFlight.IsSinglePointDebrisLeaf(rec));

            // Docked stays out of BOTH sets on purpose - it is a join transition, so
            // the single sample is the junction, not a stub.
            rec.TerminalStateValue = TerminalState.Docked;
            Assert.False(ParsekFlight.IsSinglePointDebrisLeaf(rec));
            Assert.False(ParsekFlight.IsStopMetricsExemptSinglePointDebrisLeaf(rec));

            // And Disassembled is a STUB, never a preserved in-flight leaf.
            rec.TerminalStateValue = TerminalState.Disassembled;
            Assert.False(ParsekFlight.IsStopMetricsExemptSinglePointDebrisLeaf(rec));
        }
    }
}
