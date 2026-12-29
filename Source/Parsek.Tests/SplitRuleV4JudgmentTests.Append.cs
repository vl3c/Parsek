using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Build step 4 of split rule version 4, the later flight of a committed ship
    /// (docs/dev/design-split-rule-v4.md 5.4, 1.7) and the R12 byte-equality cell: the append
    /// through the real <see cref="TreeCommitService.CommitTree"/> and the real pass, the link's
    /// three writes on the old tip, the old-tip readers (crew end states, the merge partner
    /// finder, the fold refusal), and organized rows byte-equal across a cold load, another
    /// tree's commit and a later flight of the same ship.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        // ------------------------------------------------------------------ helpers

        /// <summary>Appends the sections, points and orbit segments of <paramref name="later"/>
        /// to <paramref name="rec"/>: the live copy flown on.</summary>
        private static void FlyOn(Recording rec, Recording later)
        {
            rec.TrackSections.AddRange(later.TrackSections);
            rec.Points.AddRange(later.Points);
            rec.OrbitSegments.AddRange(later.OrbitSegments);
            rec.CachedStats = null;
            rec.CachedStatsPointCount = 0;
        }

        /// <summary>Every row of a stored tree serialized (the RECORDING node and the
        /// trajectory), keyed by id.</summary>
        private static Dictionary<string, string> AllBytes(RecordingTree tree)
            => tree.Recordings.Keys.ToDictionary(id => id, id => Bytes(tree, id), StringComparer.Ordinal);

        private static string LoneBytes(Recording rec)
        {
            var t = new RecordingTree { Id = "lone", TreeName = "lone", RootRecordingId = rec.RecordingId };
            t.AddOrReplaceRecording(rec);
            return Bytes(t, rec.RecordingId);
        }

        private static ConfigNode CrewSnapshot(string kerbal)
        {
            var v = new ConfigNode("VESSEL");
            ConfigNode part = v.AddNode("PART");
            part.AddValue("persistentId", "100000");
            part.AddValue("crew", kerbal);
            return v;
        }

        private static Recording TipOf(RecordingTree tree)
            => tree.Recordings.Values.OrderBy(r => r.StartUT).ThenBy(r => r.ChainIndex).Last();

        /// <summary>Commit 1 through the real <see cref="TreeCommitService.CommitTree"/> with the
        /// build at version 4: the stamp, the marker, the session merge and the auto group, the
        /// writes a real first commit makes, so a later commit is compared against them.</summary>
        private static void CommitThroughTheRealPath(RecordingTree tree)
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            foreach (Recording r in tree.Recordings.Values)
            {
                r.TreeId = tree.Id;
                r.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                r.SplitPending = false;
                r.SplitCommitEnd = false;
            }
            Assert.True(TreeCommitService.CommitTree(tree));
            Assert.All(Stored(tree.Id).Recordings.Values, r => Assert.Equal(SplitRuleV4.Version, r.SplitRuleVersion));
        }

        /// <summary>The committed tree read back as a live copy (another object, the same ids),
        /// the way a resumed committed vessel's tree is a copy of the committed one.</summary>
        private static RecordingTree LiveCopy(RecordingTree stored) => ThroughTheCodec(stored);

        // ------------------------------------------------------------------ the append through the real commit and pass

        // Design 5.4 and 7.3 step 4, the reviewer's later flight through the real version-4 pass
        // and the later-flight case of R12: circularize (A1 decided by the terminal orbit at the
        // commit end), commit, the real pass; fly the vessel again from its live copy (a parking
        // coast, then a deorbit), commit the copy through the real CommitTree and run the real
        // pass. Every row of commit 1 is byte-equal afterwards (this old tip was
        // already a chain piece, with no predicted part, no spawn stamp and no crew, so no link
        // field changes), the A1 boundary stands, the later flight is new rows from the commit
        // end on, nothing was folded or replaced, and a second pass changes nothing.
        // catches: the live copy replacing the organized old tip (the union or the replace path),
        // a fold of an organized piece, the session re-merge rewriting an organized row, the
        // later burn read as part of commit 1's maneuver, or the appended rows left pending.
        // The resumed recorder samples the ship at the commit end once more. Any other difference
        // in the committed part still counts.
        [Fact]
        public void LiveHeadMismatch_TheResumeSampleAtTheCommitEnd_IsNone()
        {
            Recording With(params double[] uts)
            {
                var rec = new Recording { RecordingId = "r" };
                foreach (double ut in uts)
                    rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
                return rec;
            }
            Recording committed = With(0, 50, 100);
            Assert.Null(SplitRuleV4.LiveHeadMismatch(committed, With(0, 50, 100, 101), 100));
            Assert.Null(SplitRuleV4.LiveHeadMismatch(committed, With(0, 50, 100, 100, 101), 100));
            Assert.Equal("points 3!=4", SplitRuleV4.LiveHeadMismatch(committed, With(0, 50, 60, 99, 101), 100));
            Assert.Equal("points 3!=5", SplitRuleV4.LiveHeadMismatch(committed, With(0, 50, 100, 100, 100), 100));
            Assert.Equal("points 3!=2", SplitRuleV4.LiveHeadMismatch(committed, With(0, 100), 100));
        }

        [Fact]
        public void LaterFlight_ThroughTheRealCommitAndPass_CommitOnesRowsByteEqual_TheLaterFlightAppended()
        {
            Recording c1 = Build("lfp1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(240));
            Terminal(c1, c1.EndUT);
            var tree = new RecordingTree { Id = "tp-lfp", TreeName = "lfp", RootRecordingId = "lfp1", ActiveRecordingId = "lfp1" };
            tree.AddOrReplaceRecording(c1);
            CommitThroughTheRealPath(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            output.WriteLine("commit 1:\n" + RowsWithFlags(stored));
            Assert.Contains(stored.Recordings.Values, r => F3(r.StartUT) == F3(310));
            Assert.All(stored.Recordings.Values, r => Assert.True(SplitRuleV4.IsOrganizedRow(r)));
            Dictionary<string, string> commit1 = AllBytes(stored);
            Dictionary<string, Recording> commit1Objects = stored.Recordings.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            Recording oldTip = TipOf(stored);
            double commitEnd = SplitRuleV4.CommitEndOf(oldTip);

            RecordingTree live = LiveCopy(stored);
            Recording liveTip = live.Recordings[oldTip.RecordingId];
            Assert.NotSame(oldTip, liveTip);
            // Later: a parking coast, then a deorbit burn (O -> F, L2, cut at its first burn start).
            FlyOn(liveTip, Build("lfp-later", commitEnd, Lko(600), Burn(60), Falling(600)));
            Terminal(liveTip, liveTip.EndUT);
            liveTip.TerminalStateValue = TerminalState.SubOrbital;
            liveTip.TerminalOrbitSemiMajorAxis = 500000;
            liveTip.TerminalOrbitEccentricity = 0.3;
            live.ActiveRecordingId = liveTip.RecordingId;

            Assert.True(TreeCommitService.CommitTree(live));
            Assert.Contains(logLines, l => l.Contains("split rules v4 append: later flight of '" + oldTip.RecordingId + "'"));
            RecordingTree afterCommit = Stored(tree.Id);
            Recording appended = afterCommit.Recordings.Values.Single(r => !commit1.ContainsKey(r.RecordingId));
            Assert.Equal(SplitRuleV4.Version, appended.SplitRuleVersion);
            Assert.True(appended.SplitPending, "the appended piece is pending at its commit");
            Assert.True(appended.SplitCommitEnd, "its own commit marked its path's end");
            Assert.Equal(oldTip.ChainId, appended.ChainId);
            Assert.Equal(oldTip.ChainIndex + 1, appended.ChainIndex);
            Assert.Equal(commitEnd, appended.StartUT, 6);
            Assert.Same(oldTip, afterCommit.Recordings[oldTip.RecordingId]);

            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree after = Stored(tree.Id);
            output.WriteLine("commit 2:\n" + RowsWithFlags(after));
            foreach (KeyValuePair<string, string> kv in commit1)
            {
                Assert.Same(commit1Objects[kv.Key], after.Recordings[kv.Key]);
                Assert.Equal(kv.Value, Bytes(after, kv.Key));
            }
            Assert.Contains(after.Recordings.Values, r => F3(r.StartUT) == F3(310));
            Assert.True(SplitRuleV4.IsLinkedOldTip(oldTip, after.Recordings.Values));
            var later = after.Recordings.Values.Where(r => !commit1.ContainsKey(r.RecordingId)).OrderBy(r => r.StartUT).ToList();
            Assert.NotEmpty(later);
            Assert.All(later, r => Assert.True(r.StartUT >= commitEnd - 1e-6, "a later row starts before the commit end"));
            Assert.All(after.Recordings.Values, r => Assert.True(SplitRuleV4.IsOrganizedRow(r), r.RecordingId + " left pending"));
            // The later burn is a maneuver of its own, judged on the line with the old tip as past:
            // the deorbit is cut at its first burn start, inside the later flight.
            Assert.Contains(logLines, l => l.Contains("Maneuver cut:")
                && l.Contains("man=[" + (commitEnd + 600).ToString("F1", CultureInfo.InvariantCulture)));
            Assert.Contains(later, r => F3(r.StartUT) == F3(commitEnd + 600));

            string beforeSecond = RowsWithFlags(after);
            Dictionary<string, string> bytesBeforeSecond = AllBytes(after);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree second = Stored(tree.Id);
            Assert.Equal(beforeSecond, RowsWithFlags(second));
            foreach (KeyValuePair<string, string> kv in bytesBeforeSecond) Assert.Equal(kv.Value, Bytes(second, kv.Key));
        }

        // R12 (7.3 step 4): every organized row serialized before and after a later commit of
        // another tree and a cold load (the trees through the real codecs, the load-time
        // normalization, the real pass) is byte-equal; the normalization finds nothing to add
        // on an organized row (1.7, load normalization).
        // catches: any writer of an organized row on a later pass, a later commit or a load.
        [Fact]
        public void R12_OrganizedRows_ByteEqualAfterAnotherTreesCommitAndAColdLoad()
        {
            RecordingTree a = new RecordingTree { Id = "tp-r12a", TreeName = "r12a", RootRecordingId = "r12a" };
            a.AddOrReplaceRecording(DepartureShape("r12a")());
            CommitAtVersion4(a);
            CommittedListOptimizer.RunOptimizationPass();
            Dictionary<string, string> before = AllBytes(Stored(a.Id));
            Assert.True(before.Count >= 2, "the shape was cut");

            Recording other = DepartureShape("r12b", 20000)();
            other.VesselPersistentId = 6262;
            RecordingTree b = new RecordingTree { Id = "tp-r12b", TreeName = "r12b", RootRecordingId = "r12b" };
            b.AddOrReplaceRecording(other);
            CommitAtVersion4(b);
            CommittedListOptimizer.RunOptimizationPass();
            foreach (KeyValuePair<string, string> kv in before) Assert.Equal(kv.Value, Bytes(Stored(a.Id), kv.Key));

            RecordingTree aLoaded = ThroughTheCodec(Stored(a.Id)), bLoaded = ThroughTheCodec(Stored(b.Id));
            OptimizerRepeatPassSweepTests.Reset();
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            foreach (RecordingTree t in new[] { aLoaded, bLoaded })
            {
                RecordingStore.AddCommittedTreeForTesting(t);
                foreach (Recording r in t.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                {
                    Assert.False(RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                        r, markDirty: false, context: "R12 load").AnyMutation, r.RecordingId + " normalized again");
                    RecordingStore.AddRecordingWithTreeForTesting(r);
                }
            }
            CommittedListOptimizer.RunOptimizationPass();
            foreach (KeyValuePair<string, string> kv in before) Assert.Equal(kv.Value, Bytes(Stored(a.Id), kv.Key));
        }

        // Design 5.4, the link's three writes and the old-tip readers on the appended shape: an
        // old tip that was no chain piece (one row, no cut), with a predicted tail, a spawn stamp
        // and crew. The live copy's own take-over drop (Q1b, on the clone) never reaches the
        // committed row. After the append through the real commit and pass, the old tip equals
        // its commit-1 bytes with exactly the listed edits: the chain id and index 0, the
        // predicted part dropped (its end the last flown instant), the spawn stamp moved to the
        // new tip, the derived crew end states re-read as a chain middle's (Unknown, never
        // Aboard). Its flown data, version, role and terminal fields stay.
        // catches: a link write outside the list, the predicted part kept (overlapping the later
        // flight), the stamp left on the old tip, crew read Aboard from the kept terminal, or the
        // clone's drop applied to the committed row.
        [Fact]
        public void Link_UnchainedOldTipWithAPredictedTailAndASpawnStamp_WritesOnlyTheListedFields()
        {
            Recording c1 = Build("lk1", 0, Lko(3000));
            Terminal(c1, 3000);
            c1.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 3000, endUT = 5000, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 3000, isPredicted = true,
            });
            c1.VesselSpawned = true;
            c1.SpawnedVesselPersistentId = 4242;
            c1.GhostVisualSnapshot = CrewSnapshot("Jebediah Kerman");
            c1.VesselSnapshot = CrewSnapshot("Jebediah Kerman");
            var tree = new RecordingTree { Id = "tp-lk", TreeName = "lk", RootRecordingId = "lk1", ActiveRecordingId = "lk1" };
            tree.AddOrReplaceRecording(c1);
            CommitThroughTheRealPath(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            Recording oldTip = stored.Recordings.Values.Single();
            Assert.True(string.IsNullOrEmpty(oldTip.ChainId), "one row, no chain yet");
            Assert.Equal(5000, oldTip.EndUT, 3);
            KerbalsModule.PopulateCrewEndStates(oldTip, stored);
            Assert.Equal(KerbalEndState.Aboard, oldTip.CrewEndStates["Jebediah Kerman"]);
            Recording expected = Recording.DeepClone(oldTip);
            string commit1Bytes = Bytes(stored, oldTip.RecordingId);

            RecordingTree live = LiveCopy(stored);
            Recording liveTip = live.Recordings[oldTip.RecordingId];
            Assert.True(PredictedEndingTakeover.DropPredictedEndingForTakeover(liveTip, 3000, "v4 cell").Dropped);
            Assert.Equal(commit1Bytes, Bytes(stored, oldTip.RecordingId));
            FlyOn(liveTip, Build("lk-later", 3000, Burn(30), Rails(2000, "Kerbin", 900000, 0.05)));
            Terminal(liveTip, liveTip.EndUT);
            Assert.True(TreeCommitService.CommitTree(live));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree after = Stored(tree.Id);
            output.WriteLine(RowsWithFlags(after));

            Assert.Same(oldTip, after.Recordings[oldTip.RecordingId]);
            Recording newTip = after.Recordings.Values.Where(r => r.RecordingId != oldTip.RecordingId).OrderBy(r => r.ChainIndex).Last();
            Assert.False(string.IsNullOrEmpty(oldTip.ChainId));
            Assert.Equal(0, oldTip.ChainIndex);
            Assert.True(SplitRuleV4.IsLinkedOldTip(oldTip, after.Recordings.Values));
            Assert.Equal(3000, oldTip.EndUT, 3);
            Assert.True(newTip.VesselSpawned);
            Assert.Equal(4242u, newTip.SpawnedVesselPersistentId);
            Assert.Equal(TerminalState.Orbiting, oldTip.TerminalStateValue);
            Assert.Equal(690000, oldTip.TerminalOrbitSemiMajorAxis);

            // The old tip is its commit-1 self with the listed edits and nothing else.
            expected.ChainId = oldTip.ChainId;
            expected.ChainIndex = 0;
            Assert.NotNull(SplitRuleV4.DropPredictedPartAtLink(expected, 3000));
            expected.VesselSpawned = false;
            expected.SpawnedVesselPersistentId = 0;
            expected.CrewEndStates = null;
            expected.CrewEndStatesResolved = false;
            Assert.Equal(LoneBytes(expected), LoneBytes(oldTip));

            // The crew end states are derived: read again on the appended shape, a chain middle's.
            KerbalsModule.PopulateCrewEndStates(oldTip, after);
            Assert.Equal(KerbalEndState.Unknown, oldTip.CrewEndStates["Jebediah Kerman"]);
        }

        // Design 5.4, the start of an appended piece (revision 7): a pending old tip held by a
        // live copy carries its commit's marker, and the live copy cloned from it carries the
        // marker too. The append makes the new piece through StartAppendedPiece: version 4,
        // pending, NO marker (the cut alone would have moved the clone's marker onto it). The old
        // tip keeps its own marker; the piece is marked only by its own commit, and the join at
        // the commit end is refused "commit-end".
        // catches: StartAppendedPiece not called (the piece starts marked), the append writing
        // the old tip's marker, or the merge guard joining the two commits.
        [Fact]
        public void Append_FromAMarkedClone_TheNewPieceUnmarkedUntilItsOwnCommit()
        {
            Recording c1 = DepartureShape("ap1")();
            c1.TerminalStateValue = TerminalState.Orbiting;
            var tree = new RecordingTree { Id = "tp-ap", TreeName = "ap", RootRecordingId = "ap1", ActiveRecordingId = "ap1" };
            tree.AddOrReplaceRecording(c1);
            CommitAtVersion4(tree);
            RecordingTree committed = Stored(tree.Id);
            Recording oldTip = committed.Recordings["ap1"];
            Assert.True(oldTip.SplitPending && oldTip.SplitCommitEnd, "no pass yet: pending and marked");

            RecordingTree live = LiveCopy(committed);
            Recording liveTip = live.Recordings["ap1"];
            Assert.True(liveTip.SplitCommitEnd, "the clone carries the old tip's marker");
            double commitEnd = SplitRuleV4.CommitEndOf(oldTip);
            FlyOn(liveTip, Build("ap-later", commitEnd, Burn(20), Rails(4000, "Kerbin", 900000, 0.05)));

            HashSet<string> kept = TreeCommitService.AppendLaterFlightsOfVersion4Rows(
                committed, live, out List<TreeCommitService.LaterFlightLink> links, out _);
            Assert.Single(links);
            Assert.Contains("ap1", kept);
            Assert.Same(oldTip, live.Recordings["ap1"]);
            Recording piece = live.Recordings.Values.Single(r => r.RecordingId != "ap1");
            Assert.Equal(SplitRuleV4.Version, piece.SplitRuleVersion);
            Assert.True(piece.SplitPending);
            Assert.False(piece.SplitCommitEnd, "the appended piece starts without the marker");
            Assert.True(oldTip.SplitCommitEnd, "the old tip keeps the marker its own commit wrote");

            Assert.Equal(1, SplitRuleV4.MarkCommitEnds(live, null));
            Assert.True(piece.SplitCommitEnd, "its own commit marks it");
            Assert.Equal("commit-end", SplitRuleV4.MergeRefusal(oldTip, piece, null));
        }

        // ------------------------------------------------------------------ the old-tip readers

        // Design 5.4 reader 1, crew end states: a version-4 recording with a chain successor reads
        // its crew as a chain middle's (Unknown); the same shape stamped version 3 is read as
        // today (Aboard from its terminal), and a version-4 tip with no successor too.
        // catches: the rule reaching version 1 to 3 rows, or a linked old tip read Aboard.
        [Theory]
        [InlineData(4, true, KerbalEndState.Unknown)]
        [InlineData(4, false, KerbalEndState.Aboard)]
        [InlineData(3, true, KerbalEndState.Aboard)]
        public void CrewEndStates_LinkedOldTip_ReadAsAChainMiddle_Version4Only(int version, bool successor, KerbalEndState expected)
        {
            Recording old = Build("ce1", 0, Lko(1000));
            Terminal(old, 1000);
            old.SplitRuleVersion = version;
            old.ChainId = "ce";
            old.ChainIndex = 0;
            old.GhostVisualSnapshot = CrewSnapshot("Valentina Kerman");
            old.VesselSnapshot = CrewSnapshot("Valentina Kerman");
            var tree = new RecordingTree { Id = "tp-ce", TreeName = "ce", RootRecordingId = "ce1" };
            tree.AddOrReplaceRecording(old);
            if (successor)
            {
                Recording next = Build("ce2", 1000, Lko(1000));
                next.SplitRuleVersion = version;
                next.ChainId = "ce";
                next.ChainIndex = 1;
                tree.AddOrReplaceRecording(next);
            }
            KerbalsModule.PopulateCrewEndStates(old, tree);
            Assert.Equal(expected, old.CrewEndStates["Valentina Kerman"]);
        }

        // Design 5.4 reader 2 and 1.7, the merge partner take-over: a later mission docks with the
        // ship after the append. The old tip kept a predicted ending (its terminal fields), but
        // it is a linked old tip: the finder skips it and takes the new tip. The same shape at
        // version 3 is matched exactly as today (both pieces are candidates, so none is taken).
        // catches: the finder taking over a linked old tip's ending, or the skip reaching
        // version 1 to 3 recordings.
        [Theory]
        [InlineData(4, "mp2", 1)]
        [InlineData(3, null, 2)]
        public void MergePartnerFinder_SkipsALinkedOldTip_Version4Only(int version, string expectedId, int expectedCandidates)
        {
            var tree = new RecordingTree { Id = "tp-mp", TreeName = "mp", RootRecordingId = "mp1" };
            foreach (var (id, start, index) in new[] { ("mp1", 0.0, 0), ("mp2", 1000.0, 1) })
            {
                Recording r = Build(id, start, Lko(1000));
                r.TreeId = tree.Id;
                r.SplitRuleVersion = version;
                r.ChainId = "mp";
                r.ChainIndex = index;
                r.TerminalStateValue = TerminalState.Destroyed;
                r.TerminalPredicted = true;
                tree.AddOrReplaceRecording(r);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r);
            var bp = new BranchPoint { Id = "bp-dock", UT = 100000, Type = BranchPointType.Dock, TargetVesselPersistentId = 5151 };
            Recording found = TreeCommitService.FindCommittedPredictedMergePartner(
                new RecordingTree { Id = "tp-other", TreeName = "other" }, bp, out int candidates);
            Assert.Equal(expectedCandidates, candidates);
            Assert.Equal(expectedId, found?.RecordingId);
        }

        // Design 5.4: SplitPieceFoldRefusal refuses an organized version-4 piece ("append, never
        // fold"); a pending version-4 piece and a version-3 piece are not refused by this rule.
        // catches: the refusal missing (an organized row folded into a live copy) or widened to
        // rows it does not govern.
        [Fact]
        public void FoldRefusal_AnOrganizedVersion4Piece_Refused_OthersNotByThisRule()
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            Recording organized = Stamped(Build("fr1", 0, Lko(100)));
            organized.SplitPending = false;
            Recording survivor = Stamped(Build("fr0", 0, Lko(200)));
            survivor.SplitPending = false;
            Assert.Contains("organized under split rules v4", CommittedListOptimizer.SplitPieceFoldRefusal(organized, survivor));
            Recording pending = Stamped(Build("fr2", 0, Lko(100)));
            Assert.Null(CommittedListOptimizer.SplitPieceFoldRefusal(pending, Stamped(Build("fr3", 0, Lko(200)))));
            Recording v3 = Build("fr4", 0, Lko(100));
            Assert.Null(CommittedListOptimizer.SplitPieceFoldRefusal(v3, Build("fr5", 0, Lko(200))));
        }

        // Design 5.4, the readers that already resolve the chain tip, pinned on the appended
        // shape (a version-4 old tip that kept its terminal fields, a new tip after it): the
        // spawn decision every scene reads (GhostPlaybackLogic.ShouldSpawnAtRecordingEnd, which
        // the Tracking Station's spawn gate calls first) refuses the old tip as an intermediate
        // chain segment; the past-end map ownership rule (TryDecideSuccessorTookOverPastEnd) hands
        // the vessel to the new tip; the slot walk the unfinished-flight classifier reads
        // (ResolveTerminalRecordingAcrossSwitchContinuations) ends at the new tip.
        // catches: a kept terminal on the old tip read as an ending by a spawn, the map or the
        // Re-Fly classifier.
        [Fact]
        public void TipAwareReaders_OnTheAppendedShape_ReadTheOldTipAsAChainMiddle()
        {
            var tree = new RecordingTree { Id = "tp-ta", TreeName = "ta", RootRecordingId = "ta1" };
            foreach (var (id, start, index) in new[] { ("ta1", 0.0, 0), ("ta2", 1000.0, 1) })
            {
                Recording r = Build(id, start, Lko(1000));
                r.TreeId = tree.Id;
                r.SplitRuleVersion = SplitRuleV4.Version;
                r.ChainId = "ta";
                r.ChainIndex = index;
                Terminal(r, start + 1000);
                r.VesselSnapshot = CrewSnapshot("Bill Kerman");
                tree.AddOrReplaceRecording(r);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r);
            Recording oldTip = tree.Recordings["ta1"], newTip = tree.Recordings["ta2"];
            Assert.True(SplitRuleV4.IsLinkedOldTip(oldTip, tree.Recordings.Values));

            var spawnOld = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(oldTip, false, tree);
            Assert.False(spawnOld.needsSpawn);
            Assert.Equal(GhostPlaybackLogic.IntermediateChainSegmentSpawnReason, spawnOld.reason);
            Assert.True(RecordingChainQueries.IsChainMidSegment(oldTip));
            Assert.NotEqual(GhostPlaybackLogic.IntermediateChainSegmentSpawnReason,
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(newTip, false, tree).reason);

            Assert.True(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                oldTip, oldTip.EndUT + 10, RecordingStore.CommittedRecordings, out string reason, out string detail));
            output.WriteLine(reason + " " + detail);
            Assert.Contains("successor=ta2", detail);

            Assert.Same(newTip, EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(oldTip, tree));
        }

        // ------------------------------------------------------------------ the fork at a commit end

        // Design 3.1 and 12 (revision 6, argued impossible and never given a cell): no fork starts
        // at a commit end recorded by that commit's own rows. Proof over the real Re-Fly merge
        // (MergeJournalOrchestrator.RunMerge, the only path that commits a fork): the origin,
        // pending and marked by its own commit, spans the rewind UT; the splitter cuts it into
        // HEAD (ending at the fork's start) and TIP, the supersede commit retires TIP. Read right
        // before the post-merge pass: HEAD is organized and unmarked (its end is the fork's start,
        // the organized end, never a commit end), no live row ending at the fork's start carries a
        // marker, and the superseded TIP is cleared. Two writes keep HEAD unmarked (the split
        // moves the marker to its second half, OrganizeHeadAtSplit clears it); mutated together
        // the cell reds.
        // catches: HEAD keeping the origin's marker at the cut (a fork at a commit end of the
        // commit's own rows), or the split leaving HEAD pending.
        // The second row is version 5: the same flight, too short to be cut either way, in a larger system.
        [Theory]
        [InlineData("stock", 4)]
        [InlineData("2.5x", 5)]
        public void ForkAtACommitEnd_TheRealReFlyMerge_MakesNone(string system, int version)
        {
            SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows(system));
            const double rewindUT = 500;
            Recording origin = Build("fk-origin", 0, Lko(500), Lko(1500));
            origin.TreeId = "tree_fk";
            origin.TerminalStateValue = TerminalState.Destroyed;
            origin.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            var tree = new RecordingTree { Id = "tree_fk", TreeName = "fk", RootRecordingId = origin.RecordingId };
            tree.AddOrReplaceRecording(origin);
            CommitWithItsStamp(tree);
            Assert.True(origin.SplitPending && origin.SplitCommitEnd, "commit 1 marked the origin's end");
            Assert.Equal(version, origin.SplitRuleVersion);

            Recording prov = DepartureShape("fk-prov", rewindUT)();
            prov.TreeId = "tree_fk";
            prov.MergeState = MergeState.NotCommitted;
            prov.TerminalStateValue = TerminalState.Orbiting;
            prov.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            prov.ParentBranchPointId = "bp_fk";
            RecordingStore.AddProvisional(prov);
            tree.AddOrReplaceRecording(prov);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = "rp_fk", BranchPointId = "bp_fk", FocusSlotIndex = 0, UT = rewindUT,
                        ChildSlots = new List<ChildSlot> { new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "fk-origin", Controllable = true } },
                    },
                },
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_fk", TreeId = "tree_fk", ActiveReFlyRecordingId = "fk-prov",
                    OriginChildRecordingId = "fk-origin", RewindPointId = "rp_fk", InvokedUT = rewindUT,
                    RewindPointUT = rewindUT,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            MergeJournalOrchestrator.ResetTestOverrides();
            MergeJournalOrchestrator.DurableSaveForTesting = label => { };
            string beforePass = null;
            bool hookRan = false;
            Exception inHook = null;
            // The orchestrator catches what its pass throws (the merge stands), so the hook keeps
            // its own failure and the cell rethrows it.
            MergeJournalOrchestrator.PostMergeOptimizationPassForTesting = route =>
            {
                hookRan = true;
                try
                {
                    RecordingTree t = Stored("tree_fk");
                    beforePass = RowsWithFlags(t);
                    var superseded = new HashSet<string>(scenario.RecordingSupersedes.Select(rel => rel.OldRecordingId), StringComparer.Ordinal);
                    Recording head = t.Recordings.Values.Single(r => r.RecordingId == "fk-origin");
                    Assert.Equal(rewindUT, head.EndUT, 6);
                    Assert.True(SplitRuleV4.IsOrganizedRow(head), "HEAD is organized at the split");
                    Assert.False(head.SplitCommitEnd, "HEAD's end is the fork's start, not a commit end");
                    Assert.DoesNotContain(t.Recordings.Values, r => !superseded.Contains(r.RecordingId)
                        && r.SplitCommitEnd && Math.Abs(r.EndUT - rewindUT) < 1e-6);
                    Assert.Contains(t.Recordings.Values, r => superseded.Contains(r.RecordingId) && r.RecordingId != "fk-origin");
                    Assert.All(t.Recordings.Values.Where(r => superseded.Contains(r.RecordingId)),
                        r => Assert.False(r.SplitPending, r.RecordingId + " superseded and still pending"));
                }
                catch (Exception ex) { inHook = ex; }
                CommittedListOptimizer.RunOptimizationPass();
            };
            try
            {
                Assert.True(MergeJournalOrchestrator.RunMerge(scenario.ActiveReFlySessionMarker, prov));
            }
            finally
            {
                MergeJournalOrchestrator.ResetTestOverrides();
            }
            output.WriteLine("before the post-merge pass:\n" + beforePass);
            output.WriteLine("after:\n" + RowsWithFlags(Stored("tree_fk")));
            Assert.True(hookRan, "the merge reached its post-merge pass");
            if (inHook != null) throw new Xunit.Sdk.XunitException("before the post-merge pass: " + inHook.Message);
            Assert.Contains(logLines, l => l.Contains("SplitOriginAtRewindUT") && !l.Contains("skip"));
        }

        // ------------------------------------------------------------------ time-jump windows

        // Design 3.9 and 7.3 step 4, the repeat-pass cell: a correction cut (an L2 inside a
        // transfer leg, role transfer) whose burn start lies inside a time-jump window. The scan's
        // placement (PlaceSplitOutsideDiscontinuity, then SplitRuleV4.PlacePassCut) moves it to
        // the window's edge that has a section boundary (the burn end), the rounds settle at
        // that row boundary, every row is organized, and a second pass, which finds no pending
        // row, changes no byte.
        // catches: a version-4 cut made inside a time-jump window, the merge guard reading the
        // unplaced UT (a merge / split ping-pong), or a second pass that moves the moved cut.
        [Fact]
        public void TimeJump_ACorrectionCutInsideAWindow_MovedToItsEdge_RoundsSettle_SecondPassUnchanged()
        {
            Recording rec = Build("tjc", 0, Lko(3000), Burn(60), KickToward(2000, 3060, 12000000, true), Burn(30), Falling(1000));
            rec.SegmentEvents.Add(new SegmentEvent { ut = 5040, type = SegmentEventType.TimeJump, details = "preUT=5040;postUT=5090" });
            RecordingTree tree = CommitAtVersion4(Shape(rec));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            output.WriteLine(RowsWithFlags(stored));
            Assert.Contains(logLines, l => l.Contains("Maneuver cut placed: rec=") && l.Contains("ut=5060.0") && l.Contains("placed=5090.0"));
            SortedSet<string> cuts = RowCuts(stored);
            Assert.Contains(F3(3000), cuts);
            Assert.Contains(F3(5090), cuts);
            Assert.DoesNotContain(F3(5060), cuts);
            Assert.Equal("transfer", stored.Recordings.Values.Single(r => F3(r.StartUT) == F3(5090)).SegmentRole);
            Assert.All(stored.Recordings.Values, r => Assert.True(SplitRuleV4.IsOrganizedRow(r), r.RecordingId + " left pending"));

            Dictionary<string, string> first = AllBytes(stored);
            string firstRows = RowsWithFlags(stored);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree second = Stored(tree.Id);
            Assert.Equal(firstRows, RowsWithFlags(second));
            foreach (KeyValuePair<string, string> kv in first) Assert.Equal(kv.Value, Bytes(second, kv.Key));
        }

        // Version 4's PlaceSplitOutsideDiscontinuity: a departure cut inside a time-jump window
        // with no section boundary at either edge is refused by the placement and dropped by
        // SplitRuleV4.PlacePassCut ("dropped reason=discontinuity"): no row boundary inside the
        // window or at its edges, the row organized, a second pass unchanged.
        // catches: the cut made inside the window, or the dropped entry left in the cut set (a
        // merge refused for a cut that was never made).
        [Fact]
        public void TimeJump_ADepartureCutInsideAWindowWithNoBoundaryAtItsEdges_Dropped()
        {
            Recording rec = DepartureShape("tjd")();
            rec.SegmentEvents.Add(new SegmentEvent { ut = 2990, type = SegmentEventType.TimeJump, details = "preUT=2990;postUT=3010" });
            RecordingTree tree = CommitAtVersion4(Shape(rec));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            output.WriteLine(RowsWithFlags(stored));
            Assert.Contains(logLines, l => l.Contains("Maneuver cut placed: rec=tjd ut=3000.0") && l.Contains("dropped reason=discontinuity"));
            Assert.Contains(logLines, l => l.Contains("Split refused: rec=tjd") && l.Contains("lies inside time-jump"));
            Assert.Empty(RowCuts(stored));
            Assert.All(stored.Recordings.Values, r => Assert.True(SplitRuleV4.IsOrganizedRow(r)));
            string firstRows = RowsWithFlags(stored);
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(firstRows, RowsWithFlags(Stored(tree.Id)));
        }
    }
}
