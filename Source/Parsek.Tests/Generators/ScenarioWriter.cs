using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Parsek.Tests.Generators
{
    public class ScenarioWriter
    {
        private readonly List<RecordingBuilder> v3Builders = new List<RecordingBuilder>();
        private readonly List<ConfigNode> trees = new List<ConfigNode>();
        private readonly List<(string name, ConfigNode node)> scenarioNodes = new List<(string, ConfigNode)>();
        private readonly List<(string name, ulong vesselPid, double markUT)> rescuePlacedKerbals
            = new List<(string name, ulong vesselPid, double markUT)>();
        private readonly List<(string original, string replacement)> crewReplacements
            = new List<(string, string)>();
        private readonly List<Milestone> milestones = new List<Milestone>();
        private readonly List<GameStateEvent> gameStateEvents = new List<GameStateEvent>();
        private readonly List<ConfigNode> rawMilestoneStates = new List<ConfigNode>();
        private readonly List<(string child, string parent)> groupHierarchyEntries
            = new List<(string, string)>();
        private readonly List<RewindPoint> rewindPoints = new List<RewindPoint>();
        private uint milestoneEpoch;
        private bool useV3Format;

        /// <summary>
        /// Display-name prefix stamped on each per-slot VESSEL in an RP quicksave
        /// sidecar (<c>"&lt;prefix&gt;&lt;slotIndex&gt;"</c>). Cosmetic only - slot
        /// identity is the pid + launch-guid triangle, never the name - but a second
        /// rewind fixture whose sidecar vessels are all called "B9 Slot N" is a
        /// diagnosis trap when two fixtures' logs sit side by side.
        ///
        /// <para>
        /// DEFAULTS TO <c>"B9 Slot "</c> ON PURPOSE: it preserves the B9 sidecar's
        /// existing bytes, so adding this knob changed no committed fixture. (An
        /// earlier version of this comment justified the default by naming tests that
        /// "assert the B9 sidecar's exact bytes" - NO such test exists; the honest
        /// reason is simply that the default is the historical value.) A new fixture
        /// sets its own prefix before injecting.
        /// </para>
        /// </summary>
        public string RewindSlotVesselNamePrefix { get; set; } = "B9 Slot ";

        /// <summary>
        /// Optional hook invoked once per RP quicksave sidecar, AFTER the per-slot
        /// VESSEL nodes are authored and <c>activeVessel</c> is set, so a fixture can
        /// add the UNRELATED world the re-fly must preserve (a pre-existing station, a
        /// discovered <c>SpaceObject</c>, a planted flag, prior-career debris).
        ///
        /// <para>
        /// A HOOK RATHER THAN A DATA FIELD because the interesting inputs are the
        /// nodes <see cref="BuildRewindPointQuicksave"/> already has in hand and no
        /// caller can rebuild: the donor VESSEL it clones per slot (real PART nodes,
        /// so a clone resolves in <c>PartLoader</c>) and the donor's own vessels it
        /// removed (a real asteroid with its <c>DISCOVERY</c> node is worth far more
        /// than a hand-authored one). Ordering is load-bearing: extras are APPENDED,
        /// so the focus slot's ordinal - which <c>activeVessel</c> already indexes -
        /// cannot shift.
        /// </para>
        ///
        /// <para>
        /// Null on every existing fixture, so the committed B9 / crew-loss sidecars
        /// are byte-identical.
        /// </para>
        /// </summary>
        public Action<RewindPointQuicksaveWorld> RewindPointWorldAuthor { get; set; }

        /// <summary>
        /// When true, each RP quicksave sidecar is stored the way the writer stores a
        /// current-layout point after the update: <c>&lt;rpId&gt;.sfs.gz</c> (gzip of the same
        /// plain bytes), with the record keeping the logical <c>&lt;rpId&gt;.sfs</c> name
        /// (design-recorder-format-step.md 8.6.2). False on every existing fixture: those
        /// stand for points written before the update, so they stay plain and keep testing the
        /// plain path (ruling R7).
        /// </summary>
        public bool CompressRewindPointQuicksaves { get; set; }

        // One-shot guard: InjectRewindB9 calls InjectIntoSaveFile once per target
        // file (persistent.sfs AND the run target), but the RP quicksave sidecar is a
        // single shared artifact under Parsek/RewindPoints/ that does not depend on
        // WHICH save file was just injected. Writing it on the first InjectIntoSaveFile
        // and skipping the rest avoids re-emitting the identical sidecar per target.
        private bool rewindPointSidecarsWritten;

        /// <summary>
        /// Wraps a single RecordingBuilder into a RECORDING_TREE node and adds it
        /// to the scenario. Each recording becomes a single-recording tree.
        /// Sidecar files (.prec, _vessel.craft, _ghost.craft) are also registered
        /// for writing when WithV3Format is active.
        /// </summary>
        public ScenarioWriter AddRecordingAsTree(RecordingBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            return AddRecordingsAsTree(new[] { builder });
        }

        /// <summary>
        /// Wraps multiple related RecordingBuilders into a single RECORDING_TREE node.
        /// This is used for linked chain fixtures so ParentRecordingId references stay
        /// within the same tree when injected into synthetic saves.
        /// </summary>
        /// <param name="markerKey">
        /// Optional RECORDING_TREE round-trip marker, matching the production
        /// contract in <c>ParsekScenario.SavePendingTreeIfAny</c>: <c>null</c> for a
        /// plain COMMITTED node (every fixture before the AUTOMERGE-ON-BY-DEFAULT
        /// wave), <c>"isPending"</c> for a Finalized pending tree
        /// (<c>TryRestorePendingTreeNode</c>), or <c>"isActive"</c> for a Limbo
        /// resume tree (<c>TryRestoreActiveTreeNode</c>, which re-stashes it
        /// NON-Finalized). The marker is what decides which OnLoad restore path a
        /// fixture exercises, so a fixture that wants a non-Finalized pending tree
        /// on disk has no other way to author one.
        /// </param>
        /// <param name="activeRecordingId">
        /// Optional <c>ActiveRecordingId</c> for the emitted tree. Load-bearing ONLY
        /// with <c>markerKey = "isActive"</c>, where <c>TryRestoreActiveTreeNode</c>
        /// derives the stash state from it: non-null =&gt; <c>Limbo</c>, null =&gt;
        /// <c>LimboVesselSwitch</c> (bug #266's outsider shape).
        /// </param>
        /// <param name="branchPoints">
        /// Optional branch points for the emitted tree (see <see cref="MaterializeTree"/>).
        /// Null on every fixture that predates them, which keeps those trees BP-free.
        /// </param>
        public ScenarioWriter AddRecordingsAsTree(
            IEnumerable<RecordingBuilder> builders,
            string markerKey = null,
            string activeRecordingId = null,
            IEnumerable<BranchPoint> branchPoints = null)
        {
            var builderList = ValidateTreeBuilders(builders);
            var tree = MaterializeTree(builderList, activeRecordingId, branchPoints);
            AddSerializedTree(tree, markerKey);
            RegisterV3Builders(builderList);
            return this;
        }

        /// <summary>
        /// Assembles the in-memory <see cref="RecordingTree"/> that
        /// <see cref="AddRecordingsAsTree"/> serializes, without serializing it.
        ///
        /// <para>Public so a test can assert on the EXACT tree a fixture emits rather
        /// than on a hand-built lookalike. That distinction has teeth: the tree carries
        /// no BranchPoints and no <c>ChildBranchPointId</c>, so every recording in it is
        /// a LEAF by <c>RecordingTree.GetAllLeaves</c> — including a "parent" whose
        /// children merely name it in <c>ParentRecordingId</c>. A prediction about which
        /// leaves a fixture makes spawnable is wrong if it assumes otherwise, and
        /// re-deriving it against a lookalike would reproduce the assumption instead of
        /// catching it.</para>
        /// <para>Optional <paramref name="branchPoints"/> are added as given; each child
        /// named in a branch point gets that point as its <c>ParentBranchPointId</c>, and
        /// each parent gets it as its <c>ChildBranchPointId</c> EXCEPT for a kerbal side
        /// branch (<see cref="RecordingTree.IsKerbalSideBranch"/>: a ground-part placement or
        /// a foreign inventory transfer), whose parent (the kerbal) keeps recording, exactly
        /// as the live recorder leaves it.</para>
        /// </summary>
        public static RecordingTree MaterializeTree(
            IEnumerable<RecordingBuilder> builders, string activeRecordingId = null,
            IEnumerable<BranchPoint> branchPoints = null)
        {
            var builderList = ValidateTreeBuilders(builders);

            var recordings = new List<Recording>(builderList.Count);
            Recording root = null;

            for (int i = 0; i < builderList.Count; i++)
            {
                var rec = BuildRecording(builderList[i]);
                recordings.Add(rec);
                if (root == null && string.IsNullOrEmpty(rec.ParentRecordingId))
                    root = rec;
            }

            if (root == null)
                root = recordings[0];

            var tree = new RecordingTree
            {
                Id = "tree-" + root.RecordingId,
                TreeName = root.VesselName,
                RootRecordingId = root.RecordingId,
                ActiveRecordingId = activeRecordingId
            };

            for (int i = 0; i < recordings.Count; i++)
            {
                recordings[i].TreeId = tree.Id;
                tree.Recordings[recordings[i].RecordingId] = recordings[i];
            }

            if (branchPoints != null)
            {
                foreach (BranchPoint bp in branchPoints)
                {
                    if (bp == null) continue;
                    tree.BranchPoints.Add(bp);
                    foreach (string childId in bp.ChildRecordingIds)
                    {
                        if (tree.Recordings.TryGetValue(childId, out Recording child))
                            child.ParentBranchPointId = bp.Id;
                    }
                    if (RecordingTree.IsKerbalSideBranch(bp.Type)) continue;
                    foreach (string parentId in bp.ParentRecordingIds)
                    {
                        if (tree.Recordings.TryGetValue(parentId, out Recording parent))
                            parent.ChildBranchPointId = bp.Id;
                    }
                }
            }

            return tree;
        }

        /// <summary>
        /// The branch point the live recorder writes when an EVA kerbal places a ground
        /// part (docs/parsek-flight-recorder-design.md section 4.11): parent = the
        /// kerbal's recording, child = the placed part's member recording.
        /// </summary>
        public static BranchPoint GroundPartPlacedBranch(
            string branchPointId, string kerbalRecordingId, string memberRecordingId, double placementUT)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = placementUT,
                Type = BranchPointType.GroundPartPlaced,
                ParentRecordingIds = new List<string> { kerbalRecordingId },
                ChildRecordingIds = new List<string> { memberRecordingId }
            };
        }

        /// <summary>
        /// The branch point the live recorder writes when an EVA kerbal moves a stored part
        /// into or out of a FOREIGN vessel's inventory (docs/parsek-flight-recorder-design.md
        /// section 4.12): parent = the kerbal's recording, child = the foreign vessel's
        /// member recording. Like a placement, the kerbal keeps recording, so
        /// <see cref="MaterializeTree"/> leaves his <c>ChildBranchPointId</c> unset.
        /// </summary>
        public static BranchPoint InventoryTransferBranch(
            string branchPointId, string kerbalRecordingId, string memberRecordingId, double transferUT)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = transferUT,
                Type = BranchPointType.InventoryTransfer,
                ParentRecordingIds = new List<string> { kerbalRecordingId },
                ChildRecordingIds = new List<string> { memberRecordingId }
            };
        }

        /// <summary>
        /// The branch point the live recorder writes when a crew member goes EVA
        /// (docs/parsek-flight-recorder-design.md section 4.6 / 9A.D): parent = the
        /// vessel's recording, children = the vessel's continuation (same pid) and the
        /// kerbal's recording.
        /// </summary>
        public static BranchPoint EvaBranch(
            string branchPointId, string vesselRecordingId, string vesselContinuationId,
            string kerbalRecordingId, double evaUT)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = evaUT,
                Type = BranchPointType.EVA,
                SplitCause = "EVA",
                ParentRecordingIds = new List<string> { vesselRecordingId },
                ChildRecordingIds = new List<string> { vesselContinuationId, kerbalRecordingId }
            };
        }

        /// <summary>
        /// The branch point the live recorder writes when an EVA kerbal boards a vessel
        /// (<c>ParsekFlight.HandleTreeBoardMerge</c>): parents = the kerbal's recording and
        /// the boarded vessel's recording, child = the merged vessel (the boarded vessel's
        /// pid).
        /// </summary>
        public static BranchPoint BoardBranch(
            string branchPointId, string kerbalRecordingId, string vesselRecordingId,
            string mergedRecordingId, double boardUT)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = boardUT,
                Type = BranchPointType.Board,
                MergeCause = "BOARD",
                ParentRecordingIds = new List<string> { kerbalRecordingId, vesselRecordingId },
                ChildRecordingIds = new List<string> { mergedRecordingId }
            };
        }

        /// <summary>
        /// The branch point the live recorder writes when its vessel docks
        /// (<c>ParsekFlight.HandleTreeDockMerge</c>): parents = the recorder's own recording
        /// (plus the partner's when the partner is in the same tree), child = the merged
        /// vessel. <paramref name="targetVesselPid"/> / <paramref name="targetVesselGuid"/> are
        /// the couple-event partner stamp (<c>targetVesselPid</c> / <c>targetVesselGuid</c>);
        /// leave the guid null to author an older save that predates the guid stamp.
        /// </summary>
        public static BranchPoint DockBranch(
            string branchPointId, IEnumerable<string> parentRecordingIds,
            string mergedRecordingId, double dockUT,
            uint targetVesselPid = 0, string targetVesselGuid = null)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = dockUT,
                Type = BranchPointType.Dock,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string>(parentRecordingIds),
                ChildRecordingIds = new List<string> { mergedRecordingId },
                TargetVesselPersistentId = targetVesselPid,
                TargetVesselGuid = targetVesselPid != 0 ? targetVesselGuid : null
            };
        }

        /// <summary>
        /// A vessel separation (staging / decoupling) split: parent = the pre-split
        /// recording, children = the separated vessels. Pass
        /// <paramref name="type"/> <see cref="BranchPointType.Undock"/> for an undock.
        /// </summary>
        /// <paramref name="parentContinues"/> authors the coalescer shape (a decouple or
        /// breakup whose parent recording keeps recording past it, key <c>parentContinues</c>).
        public static BranchPoint SeparationBranch(
            string branchPointId, string parentRecordingId, IEnumerable<string> childRecordingIds,
            double splitUT, BranchPointType type = BranchPointType.JointBreak,
            bool parentContinues = false)
        {
            return new BranchPoint
            {
                Id = branchPointId,
                UT = splitUT,
                Type = type,
                SplitCause = type == BranchPointType.Undock ? "UNDOCK" : "DECOUPLE",
                ParentRecordingIds = new List<string> { parentRecordingId },
                ChildRecordingIds = new List<string>(childRecordingIds),
                ParentContinues = parentContinues
            };
        }

        private static List<RecordingBuilder> ValidateTreeBuilders(
            IEnumerable<RecordingBuilder> builders)
        {
            if (builders == null)
                throw new ArgumentNullException(nameof(builders));

            var builderList = new List<RecordingBuilder>();
            foreach (var builder in builders)
            {
                if (builder == null)
                    throw new ArgumentException("Recording tree builders cannot contain null entries.", nameof(builders));
                builderList.Add(builder);
            }

            if (builderList.Count == 0)
                throw new ArgumentException("Recording tree requires at least one builder.", nameof(builders));

            return builderList;
        }

        /// <summary>
        /// Adds a pre-built RECORDING_TREE ConfigNode to be emitted in the scenario.
        /// The node should be built via RecordingTree.Save().
        /// </summary>
        public ScenarioWriter AddTree(ConfigNode treeNode)
        {
            trees.Add(treeNode);
            return this;
        }

        /// <summary>Adds a node the product wrote for the scenario itself, such as a mission entry.</summary>
        public ScenarioWriter AddScenarioNode(string name, ConfigNode node)
        {
            scenarioNodes.Add((name, node));
            return this;
        }

        public ScenarioWriter WithV3Format(bool v3 = true)
        {
            useV3Format = v3;
            return this;
        }

        public ScenarioWriter AddCrewReplacement(string original, string replacement)
        {
            crewReplacements.Add((original, replacement));
            return this;
        }

        /// <summary>
        /// A #615 rescue-completion marker: the kerbal the rescue path placed on vessel
        /// <paramref name="vesselPid"/>, at <paramref name="markUT"/> (NaN writes no markUT key).
        /// </summary>
        public ScenarioWriter AddRescuePlacedKerbal(string name, ulong vesselPid, double markUT = double.NaN)
        {
            rescuePlacedKerbals.Add((name, vesselPid, markUT));
            return this;
        }

        public ScenarioWriter WithMilestoneEpoch(uint epoch)
        {
            milestoneEpoch = epoch;
            return this;
        }

        public ScenarioWriter AddRawMilestoneState(ConfigNode stateNode)
        {
            rawMilestoneStates.Add(stateNode);
            return this;
        }

        public ScenarioWriter AddGroupHierarchyEntry(string child, string parent)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent))
                return this;
            groupHierarchyEntries.Add((child, parent));
            return this;
        }

        /// <summary>
        /// Registers a <see cref="RewindPoint"/> to be emitted in the scenario's
        /// <c>REWIND_POINTS</c> block (mirrors <see cref="ParsekScenario"/>'s
        /// <c>SaveStagingList("REWIND_POINTS", ...)</c> shape: a parent
        /// <c>REWIND_POINTS</c> node with one <c>POINT</c> child per RP). Used by
        /// the rewindable-tree fixture (B9) so an injected save can carry a
        /// re-fly-able RewindPoint alongside its committed tree. The RP's quicksave
        /// sidecar is written by <see cref="WriteRewindPointSaveFiles"/>.
        /// </summary>
        public ScenarioWriter AddRewindPoint(RewindPoint rp)
        {
            if (rp == null)
                throw new ArgumentNullException(nameof(rp));
            rewindPoints.Add(rp);
            return this;
        }

        /// <summary>
        /// Derives the synthetic <see cref="Recording.VesselPersistentId"/> a
        /// recording id maps to under this writer's serialization (FNV-1a, the same
        /// hash <see cref="BuildRecording"/> applies). Exposed so a rewindable-tree
        /// fixture can populate a <see cref="RewindPoint.PidSlotMap"/> that matches
        /// the pids the injected recordings actually carry.
        /// </summary>
        public static uint DeriveVesselPersistentId(string recordingId)
        {
            return StableHashToUint(recordingId ?? "");
        }

        /// <summary>
        /// Derives the root-part <c>persistentId</c> a recording id's slot carries in
        /// the RP quicksave sidecar. Distinct from <see cref="DeriveVesselPersistentId"/>
        /// (the ":root" salt) so the vessel-level and root-part pids never collide,
        /// letting the fixture populate a <see cref="RewindPoint.RootPartPidMap"/> that
        /// matches the sidecar's cloned root PART nodes and exercises the strip's
        /// root-part fallback path (<c>PostLoadStripper</c> / the pre-load
        /// <c>ScrubQuicksaveToSelectedSlotForReFly</c>).
        /// </summary>
        public static uint DeriveRootPartPersistentId(string recordingId)
        {
            return StableHashToUint((recordingId ?? "") + ":root");
        }

        internal ScenarioWriter AddMilestone(Milestone milestone)
        {
            milestones.Add(milestone);
            return this;
        }

        internal ScenarioWriter AddGameStateEvent(GameStateEvent e)
        {
            gameStateEvents.Add(e);
            return this;
        }

        public ConfigNode BuildScenarioNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "5, 6, 7, 8");

            foreach (var tree in trees)
                node.AddNode("RECORDING_TREE", tree);
            foreach (var (name, scenarioNode) in scenarioNodes)
                node.AddNode(name, scenarioNode);

            if (crewReplacements.Count > 0)
            {
                var crNode = node.AddNode("CREW_REPLACEMENTS");
                foreach (var (original, replacement) in crewReplacements)
                {
                    var entry = crNode.AddNode("ENTRY");
                    entry.AddValue("original", original);
                    entry.AddValue("replacement", replacement);
                }
            }

            if (rescuePlacedKerbals.Count > 0)
            {
                var rpNode = node.AddNode(CrewReservationManager.RescuePlacedNodeName);
                foreach (var (name, vesselPid, markUT) in rescuePlacedKerbals)
                {
                    var entry = rpNode.AddNode("ENTRY");
                    entry.AddValue("name", name);
                    entry.AddValue("vesselPid", vesselPid.ToString(CultureInfo.InvariantCulture));
                    if (!double.IsNaN(markUT))
                        entry.AddValue(CrewReservationManager.RescueMarkUTKey,
                            markUT.ToString("R", CultureInfo.InvariantCulture));
                }
            }

            if (milestones.Count > 0)
            {
                var ic = CultureInfo.InvariantCulture;
                node.AddValue("milestoneEpoch", milestoneEpoch.ToString(ic));

                foreach (var m in milestones)
                {
                    var stateNode = node.AddNode("MILESTONE_STATE");
                    stateNode.AddValue("id", m.MilestoneId ?? "");
                    stateNode.AddValue("lastReplayedIdx",
                        m.LastReplayedEventIndex.ToString(ic));
                }
            }

            foreach (var rawMs in rawMilestoneStates)
                node.AddNode("MILESTONE_STATE", rawMs);

            if (groupHierarchyEntries.Count > 0)
            {
                var hierarchyNode = node.AddNode("GROUP_HIERARCHY");
                foreach (var (child, parent) in groupHierarchyEntries)
                {
                    var entry = hierarchyNode.AddNode("ENTRY");
                    entry.AddValue("child", child);
                    entry.AddValue("parent", parent);
                }
            }

            // REWIND_POINTS block: one POINT child per RewindPoint. Matches the
            // parent-node + POINT-child shape ParsekScenario.SaveRewindStagingState
            // writes (via SaveStagingList), so ParsekScenario.LoadRewindStagingState
            // deserializes an injected fixture RP identically to a live one.
            if (rewindPoints.Count > 0)
            {
                var rpParent = node.AddNode("REWIND_POINTS");
                foreach (var rp in rewindPoints)
                    rp?.SaveInto(rpParent);
            }

            return node;
        }

        public string SerializeConfigNode(ConfigNode node, string nodeName, int baseIndent = 1)
        {
            var sb = new StringBuilder();
            WriteNode(sb, node, nodeName, baseIndent);
            return sb.ToString();
        }

        internal static void WriteNode(StringBuilder sb, ConfigNode node, string nodeName, int indent)
        {
            string tabs = new string('\t', indent);
            sb.AppendLine($"{tabs}{nodeName}");
            sb.AppendLine($"{tabs}{{");

            string innerTabs = new string('\t', indent + 1);

            // Values first
            foreach (ConfigNode.Value val in node.values)
                sb.AppendLine($"{innerTabs}{val.name} = {val.value}");

            // Then child nodes
            foreach (ConfigNode child in node.nodes)
                WriteNode(sb, child, child.name, indent + 1);

            sb.AppendLine($"{tabs}}}");
        }

        public string InjectIntoSave(string saveContent)
        {
            var scenarioNode = BuildScenarioNode();
            string serialized = SerializeConfigNode(scenarioNode, "SCENARIO", 1);

            // Remove existing ParsekScenario block if present
            saveContent = RemoveExistingScenario(saveContent);

            // Find FLIGHTSTATE and insert before it
            int flightstateIdx = saveContent.IndexOf("\tFLIGHTSTATE", StringComparison.Ordinal);
            if (flightstateIdx < 0)
                throw new InvalidOperationException("Could not find FLIGHTSTATE in save file");

            return saveContent.Insert(flightstateIdx, serialized);
        }

        public void InjectIntoSaveFile(string inputPath, string outputPath)
        {
            string content = File.ReadAllText(inputPath);
            string modified = InjectIntoSave(content);
            File.WriteAllText(outputPath, modified);

            // If v3 format, write sidecar files alongside the save
            if (useV3Format)
            {
                string saveDir = Path.GetDirectoryName(outputPath);
                WriteSidecarFiles(saveDir);
            }

            // Write milestone and event sidecar files
            if (milestones.Count > 0 || gameStateEvents.Count > 0)
            {
                string saveDir = Path.GetDirectoryName(outputPath);
                WriteGameStateFiles(saveDir);
            }

            // Write rewind save files for v3 recordings that have rewind saves
            if (useV3Format)
            {
                string saveDir = Path.GetDirectoryName(outputPath);
                WriteRewindSaveFiles(saveDir, inputPath);
            }

            // Write RewindPoint quicksave sidecars for any registered RPs, ONCE per
            // writer (see rewindPointSidecarsWritten). The un-injected input save is
            // the donor: WriteRewindPointSaveFiles clones its command vessel per
            // controllable slot and stamps the slot's mapped pids, so the sidecar
            // carries the vessels the RP's PidSlotMap references (the mechanics under
            // test are strip/restore/marker/merge; live-load fidelity is operator-
            // verified).
            if (rewindPoints.Count > 0 && !rewindPointSidecarsWritten)
            {
                string saveDir = Path.GetDirectoryName(outputPath);
                WriteRewindPointSaveFiles(saveDir, inputPath);
                rewindPointSidecarsWritten = true;
            }
        }

        /// <summary>
        /// Appends this writer's RECORDING_TREE nodes to the save's EXISTING ParsekScenario
        /// block, just before its closing brace, and leaves every other line of the save as it
        /// was. <see cref="InjectIntoSave"/> replaces the whole block, which is right for a
        /// synthetic host and wrong for a RECORDED one: the host's committed trees, milestone
        /// state and settings live in that block. Trees only: a writer carrying crew
        /// replacements, milestones, a group hierarchy or rewind points is refused, as is a
        /// save with no ParsekScenario block or one that already names a tree id this writer
        /// would add. The block's own line ending is kept.
        /// </summary>
        public string AppendTreesIntoExistingScenario(string saveContent)
        {
            if (saveContent == null)
                throw new ArgumentNullException(nameof(saveContent));
            if (crewReplacements.Count > 0 || milestones.Count > 0 || rawMilestoneStates.Count > 0
                || groupHierarchyEntries.Count > 0 || rewindPoints.Count > 0)
                throw new InvalidOperationException(
                    "append mode carries recording trees only (crew replacements, milestones, "
                    + "group hierarchy and rewind points need the whole-block InjectIntoSave)");
            if (trees.Count == 0)
                throw new InvalidOperationException("append mode has no recording tree to add");

            var lines = saveContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int closeIdx = FindParsekScenarioCloseLine(lines);
            if (closeIdx < 0)
                throw new InvalidOperationException(
                    "append mode needs an existing ParsekScenario block; the save has none");

            foreach (var tree in trees)
            {
                string id = tree.GetValue("id");
                if (!string.IsNullOrEmpty(id)
                    && Array.Exists(lines, l => l.Trim() == "id = " + id))
                    throw new InvalidOperationException(
                        "append mode refuses a tree id the save already carries: " + id);
            }

            var sb = new StringBuilder();
            foreach (var tree in trees)
                WriteNode(sb, tree, "RECORDING_TREE", 2);
            string[] added = sb.ToString().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');

            var result = new List<string>(lines.Length + added.Length);
            for (int i = 0; i < closeIdx; i++)
                result.Add(lines[i]);
            result.AddRange(added);
            for (int i = closeIdx; i < lines.Length; i++)
                result.Add(lines[i]);

            string sep = saveContent.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        /// <summary>
        /// <see cref="AppendTreesIntoExistingScenario"/> over a file, plus this writer's own
        /// recording sidecars (v3 only) next to it. Existing sidecars are never purged.
        /// </summary>
        public void AppendIntoSaveFile(string inputPath, string outputPath)
        {
            string content = File.ReadAllText(inputPath);
            File.WriteAllText(outputPath, AppendTreesIntoExistingScenario(content));
            if (useV3Format)
                WriteSidecarFiles(Path.GetDirectoryName(outputPath));
        }

        /// <summary>
        /// The index of the closing-brace line of the save's ParsekScenario SCENARIO block, or
        /// -1 when there is none. Same brace walk as <see cref="RemoveExistingScenario"/>.
        /// </summary>
        internal static int FindParsekScenarioCloseLine(string[] lines)
        {
            for (int i = 0; i + 2 < lines.Length; i++)
            {
                if (lines[i].TrimStart('\t', ' ') != "SCENARIO"
                    || lines[i + 1].TrimStart('\t', ' ') != "{"
                    || !lines[i + 2].TrimStart('\t', ' ').StartsWith(
                        "name = ParsekScenario", StringComparison.Ordinal))
                    continue;
                int depth = 0;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string lt = lines[j].TrimStart('\t', ' ');
                    if (lt.StartsWith("{")) depth++;
                    if (lt.StartsWith("}"))
                    {
                        depth--;
                        if (depth == 0)
                            return j;
                    }
                }
                return -1;
            }
            return -1;
        }

        /// <summary>
        /// Number of v3 recording builders registered with this writer —
        /// used by InjectAllRecordings to compute the exact expected sidecar
        /// file count without maintaining a brittle magic number.
        /// </summary>
        public int V3BuilderCount => v3Builders.Count;

        /// <summary>
        /// Deletes the entire Parsek/Recordings/ sidecar directory under
        /// saveDir so a subsequent WriteSidecarFiles call starts from a clean
        /// slate. Without this purge, recordings from a previous InjectAllRecordings
        /// run with different (GUID-keyed) IDs survive on disk as orphans, and
        /// KSP's load-time orphan sweep in RecordingStore later deletes them
        /// along with any of the current run's sidecars that happen to share
        /// the victim set. Call this before WriteSidecarFiles / InjectIntoSaveFile
        /// when you want the final on-disk state to match the just-written scenario.
        /// </summary>
        public void PurgeRecordingSidecars(string saveDir)
        {
            if (string.IsNullOrEmpty(saveDir))
                return;

            string recordingsDir = Path.Combine(saveDir, "Parsek", "Recordings");
            if (Directory.Exists(recordingsDir))
                Directory.Delete(recordingsDir, recursive: true);
        }

        /// <summary>
        /// Guarded preflight used by InjectAllRecordings. Refuses the inject when
        /// a running KSP instance still has KSP.log open, which would race the
        /// game and wipe or rewrite its current save-side data.
        /// </summary>
        public bool TryPurgeRecordingSidecarsForInject(
            string saveDir,
            string kspLogPath,
            out string refusalMessage)
        {
            refusalMessage = null;
            string lockedLogPath;
            if (IsExclusiveReadWriteProbeBlocked(kspLogPath, out lockedLogPath))
            {
                string recordingsDir = string.IsNullOrEmpty(saveDir)
                    ? "(purge skipped)"
                    : Path.Combine(saveDir, "Parsek", "Recordings");
                refusalMessage =
                    $"InjectAllRecordings refused to purge '{recordingsDir}' because KSP.log '{lockedLogPath}' is locked by another process. Close KSP or point KSPDIR at a different install/save before rerunning.";
                ParsekLog.Error("SyntheticInjector", refusalMessage);
                return false;
            }

            if (string.IsNullOrEmpty(saveDir))
                return true;

            PurgeRecordingSidecars(saveDir);
            return true;
        }

        internal static bool IsExclusiveReadWriteProbeBlocked(string path, out string normalizedPath)
        {
            normalizedPath = null;
            if (string.IsNullOrWhiteSpace(path))
                return false;

            normalizedPath = Path.GetFullPath(path);
            if (!File.Exists(normalizedPath))
                return false;

            try
            {
                using (File.Open(normalizedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    return false;
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>
        /// Writes recording sidecar files for all v3 recordings to the
        /// Parsek/Recordings/ subdirectory relative to the given save directory.
        /// Uses RecordingStore's test-facing save path so generated corpora
        /// stay aligned with live sidecar behavior.
        /// </summary>
        public void WriteSidecarFiles(string saveDir)
        {
            string recordingsDir = Path.Combine(saveDir, "Parsek", "Recordings");
            if (!Directory.Exists(recordingsDir))
                Directory.CreateDirectory(recordingsDir);

            foreach (var builder in v3Builders)
            {
                string id = builder.GetRecordingId();

                // Write .prec trajectory file
                var sourceTrajNode = builder.BuildTrajectoryNode();
                var recording = new Recording
                {
                    RecordingId = id,
                    RecordingFormatVersion = builder.GetFormatVersion(),
                    RecordingSchemaGeneration = builder.GetSchemaGeneration(),
                    VesselName = builder.GetVesselName(),
                    VesselSnapshot = builder.GetVesselSnapshot()?.CreateCopy(),
                    GhostVisualSnapshot = builder.GetGhostVisualSnapshot()?.CreateCopy(),
                    FilesDirty = true,
                };
                recording.GhostSnapshotMode = RecordingSidecarStore.DetermineGhostSnapshotMode(recording);
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(sourceTrajNode, recording);
                string precPath = Path.Combine(recordingsDir, $"{id}.prec");
                string vesselPath = Path.Combine(recordingsDir, $"{id}_vessel.craft");
                string ghostPath = Path.Combine(recordingsDir, $"{id}_ghost.craft");
                if (!RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                        recording, precPath, vesselPath, ghostPath, incrementEpoch: false))
                    throw new InvalidOperationException($"Failed to write sidecar files for {id}");
            }
        }

        /// <summary>
        /// Writes milestones.pgsm and events.pgse sidecar files to the
        /// Parsek/GameState/ subdirectory relative to the save directory.
        /// </summary>
        public void WriteGameStateFiles(string saveDir)
        {
            string gameStateDir = Path.Combine(saveDir, "Parsek", "GameState");
            if (!Directory.Exists(gameStateDir))
                Directory.CreateDirectory(gameStateDir);

            if (milestones.Count > 0)
            {
                var rootNode = new ConfigNode("PARSEK_MILESTONES");
                rootNode.AddValue("version", "1");
                foreach (var m in milestones)
                {
                    ConfigNode milestoneNode = rootNode.AddNode("MILESTONE");
                    m.SerializeInto(milestoneNode);
                }
                rootNode.Save(Path.Combine(gameStateDir, "milestones.pgsm"));
            }

            if (gameStateEvents.Count > 0)
            {
                var rootNode = new ConfigNode("PARSEK_GAME_STATE");
                rootNode.AddValue("version", "1");
                foreach (var e in gameStateEvents)
                {
                    ConfigNode eventNode = rootNode.AddNode("GAME_STATE_EVENT");
                    e.SerializeInto(eventNode);
                }
                rootNode.Save(Path.Combine(gameStateDir, "events.pgse"));
            }
        }

        /// <summary>
        /// Copies the source save as each v3 recording's rewind quicksave .sfs file
        /// in the Parsek/Saves/ subdirectory.
        /// </summary>
        public void WriteRewindSaveFiles(string saveDir, string sourceSavePath)
        {
            if (!File.Exists(sourceSavePath)) return;

            foreach (var builder in v3Builders)
            {
                string rewindName = builder.GetRewindSaveFileName();
                if (string.IsNullOrEmpty(rewindName)) continue;

                string savesDir = Path.Combine(saveDir, "Parsek", "Saves");
                if (!Directory.Exists(savesDir))
                    Directory.CreateDirectory(savesDir);

                string destPath = Path.Combine(savesDir, rewindName + ".sfs");
                File.Copy(sourceSavePath, destPath, true);
            }
        }

        /// <summary>
        /// Writes each registered <see cref="RewindPoint"/>'s quicksave sidecar to
        /// <c>saves/&lt;save&gt;/Parsek/RewindPoints/&lt;rpId&gt;.sfs</c> (the path
        /// <see cref="RewindInvoker.CanInvoke"/> probes on disk, resolved from
        /// <see cref="RewindPoint.QuicksaveFilename"/>). Skips RPs with no
        /// QuicksaveFilename.
        ///
        /// <para>
        /// The sidecar is NOT a bare copy of <paramref name="sourceSavePath"/>: a
        /// re-fly's pre-load selected-slot scrub
        /// (<c>RewindInvoker.ScrubQuicksaveToSelectedSlotForReFly</c>) and post-load
        /// <c>PostLoadStripper</c> both KEEP only vessels whose <c>persistentId</c> the
        /// RP's <see cref="RewindPoint.PidSlotMap"/> / <see cref="RewindPoint.RootPartPidMap"/>
        /// references, and STRIP the rest; a vessel-less or unmatched-pid quicksave
        /// makes the scrub keep nothing and the Activate fail. So for each RP this
        /// builds a scene state carrying exactly one controllable VESSEL per child slot,
        /// each stamped with the slot's mapped vessel + root-part pids and cloned from
        /// the host save's own command vessel when present (real parts, so the deep-parse
        /// precondition resolves them). The tree / RP / sidecar pid triangle is thus
        /// consistent. Live-load fidelity of the clones remains operator-verified.
        /// </para>
        /// </summary>
        public void WriteRewindPointSaveFiles(string saveDir, string sourceSavePath)
        {
            if (string.IsNullOrEmpty(saveDir) || !File.Exists(sourceSavePath))
                return;

            ConfigNode donorRoot = ConfigNode.Load(sourceSavePath);

            foreach (var rp in rewindPoints)
            {
                if (rp == null || string.IsNullOrEmpty(rp.QuicksaveFilename))
                    continue;

                // QuicksaveFilename is a save-relative path ("Parsek/RewindPoints/<id>.sfs").
                string destPath = Path.Combine(saveDir, rp.QuicksaveFilename);
                string destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);

                BuildRewindPointQuicksave(donorRoot, rp, destPath, trees,
                    RewindSlotVesselNamePrefix, RewindPointWorldAuthor);
                if (CompressRewindPointQuicksaves)
                {
                    string plainCopy = destPath + ".plain";
                    File.Move(destPath, plainCopy);
                    if (!RewindFileContainer.TryWriteCompressedFromPlain(
                            plainCopy, destPath, out _, out string reason))
                        throw new IOException("compressed RP sidecar not written: " + reason);
                    File.Delete(plainCopy);
                }
            }
        }

        /// <summary>
        /// Builds one RP quicksave: rewrites <paramref name="donorRoot"/>'s FLIGHTSTATE
        /// to hold exactly one controllable VESSEL per child slot in
        /// <paramref name="rp"/>, each stamped with the slot's mapped vessel- and
        /// root-part pids, then saves to <paramref name="destPath"/>. A donor command
        /// vessel (first non-asteroid VESSEL) is cloned per slot when present so its
        /// parts resolve in PartLoader; otherwise a minimal stock-pod VESSEL is
        /// synthesized. <c>activeVessel</c> is set to the focus slot's ordinal.
        /// <para>
        /// <paramref name="worldAuthor"/> (see
        /// <see cref="RewindPointWorldAuthor"/>) is the optional seam for adding the
        /// UNRELATED world a preservation fixture needs; it runs last and appends, so
        /// the focus slot's ordinal is unaffected.
        /// </para>
        /// </summary>
        internal static void BuildRewindPointQuicksave(
            ConfigNode donorRoot, RewindPoint rp, string destPath,
            IEnumerable<ConfigNode> treeNodes = null,
            string slotVesselNamePrefix = "B9 Slot ",
            Action<RewindPointQuicksaveWorld> worldAuthor = null)
        {
            var ic = CultureInfo.InvariantCulture;

            // ConfigNode.Load on a KSP .sfs returns a wrapper whose child is GAME; be
            // robust to either shape (wrapper-with-GAME, or a bare GAME node) and
            // re-emit a single GAME wrapper on save so the sidecar is a valid save.
            ConfigNode root = (donorRoot != null && donorRoot.CountNodes > 0)
                ? donorRoot.CreateCopy()
                : new ConfigNode();
            ConfigNode game = root.GetNode("GAME") ?? root;
            ConfigNode flightState = game.GetNode("FLIGHTSTATE") ?? game.AddNode("FLIGHTSTATE");

            // Pick a donor VESSEL template BEFORE clearing (first controllable, i.e.
            // non-asteroid, vessel). When absent we synthesize a minimal stock pod.
            ConfigNode donorVessel = SelectDonorVessel(flightState);

            // Snapshot the donor's own vessels before clearing so a world author can
            // re-admit real ones (an asteroid with its DISCOVERY node beats any
            // hand-authored SpaceObject). Copies, because RemoveNodes drops the
            // originals from the tree we are rewriting.
            var removedDonorVessels = new List<ConfigNode>();
            foreach (ConfigNode existing in flightState.GetNodes("VESSEL"))
            {
                if (existing != null) removedDonorVessels.Add(existing.CreateCopy());
            }

            flightState.RemoveNodes("VESSEL");

            // Controllable slots in stable slot-index order.
            var slots = new List<ChildSlot>();
            if (rp.ChildSlots != null)
            {
                foreach (var s in rp.ChildSlots)
                    if (s != null && s.Controllable) slots.Add(s);
            }
            slots.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));

            int activeOrdinal = 0;
            for (int ordinal = 0; ordinal < slots.Count; ordinal++)
            {
                ChildSlot slot = slots[ordinal];
                uint vesselPid = ReverseLookupPid(rp.PidSlotMap, slot.SlotIndex);
                uint rootPid = ReverseLookupPid(rp.RootPartPidMap, slot.SlotIndex);

                // AddNode(ConfigNode) adds by reference, so clone per slot (the
                // proven CreateCopy pattern) - two slots must be two distinct nodes.
                ConfigNode vessel = donorVessel != null
                    ? flightState.AddNode(donorVessel.CreateCopy())
                    : BuildSyntheticVessel(flightState);
                StampVesselIdentity(vessel, vesselPid, rootPid,
                    (slotVesselNamePrefix ?? "B9 Slot ") + slot.SlotIndex.ToString(ic),
                    DeriveVesselLaunchGuid(slot.OriginChildRecordingId));

                if (slot.SlotIndex == rp.FocusSlotIndex)
                    activeOrdinal = ordinal;
            }

            SetOrAddValue(flightState, "activeVessel", activeOrdinal.ToString(ic));

            // The UNRELATED world, appended AFTER activeVessel is set so the focus
            // slot's ordinal cannot move (see RewindPointWorldAuthor).
            if (worldAuthor != null)
            {
                worldAuthor(new RewindPointQuicksaveWorld(
                    rp, flightState, donorVessel, removedDonorVessels));
            }

            // R1-EMPTY-PROVISIONAL discriminating experiment. A PRODUCTION
            // RewindPoint is a full GamePersistence.SaveGame taken mid-flight, so its
            // .sfs carries the live tree as RECORDING_TREE isActive=True (written by
            // ParsekScenario.SaveActiveTreeIfAny, ParsekScenario.cs:1856-1858). The
            // injected sidecar never authored one, so ParsekScenario.OnLoad after a
            // fixture re-fly saw savedRecNodes=0 / savedTreeRecs=0 /
            // activeTreeRestoredFromSave=False and TryRestoreActiveTreeNode's
            // unconditional PopPendingTree eviction never ran at all - a
            // FIXTURE-shaped divergence from production that R1 flight 3's diagnosis
            // mistook for a product defect. Authoring the node here makes the
            // injected RP production-shaped, so the next R1 run discriminates
            // "fixture artifact" from "real defect" instead of confounding them.
            AttachActiveTreeNodeForRp(game, rp, treeNodes);

            // Emit a single guaranteed GAME wrapper (ConfigNode.Save writes CONTENTS,
            // not the node's own name, so wrap the GAME subtree in a fresh root).
            ConfigNode gameCopy = game.CreateCopy();
            gameCopy.name = "GAME";
            var outRoot = new ConfigNode();
            outRoot.AddNode(gameCopy);
            outRoot.Save(destPath);
        }

        // First non-asteroid VESSEL under FLIGHTSTATE, or null. Asteroids/comets
        // (type SpaceObject) are not controllable command vessels, so they are a poor
        // clone template for a re-fly slot.
        private static ConfigNode SelectDonorVessel(ConfigNode flightState)
        {
            if (flightState == null) return null;
            ConfigNode[] vessels = flightState.GetNodes("VESSEL");
            ConfigNode firstAny = null;
            for (int i = 0; i < vessels.Length; i++)
            {
                if (vessels[i] == null) continue;
                if (firstAny == null) firstAny = vessels[i];
                string type = vessels[i].GetValue("type");
                if (!string.Equals(type, "SpaceObject", StringComparison.Ordinal))
                    return vessels[i];
            }
            return firstAny;
        }

        // Minimal stock-pod VESSEL when the host save carries no command vessel to
        // clone (headless unit fixtures). The part name is a real stock part so the
        // deep-parse precondition resolves it live; live-load fidelity of this minimal
        // node is operator-verified (PENDING-OPERATOR).
        private static ConfigNode BuildSyntheticVessel(ConfigNode flightState)
        {
            ConfigNode v = flightState.AddNode("VESSEL");
            v.AddValue("type", "Ship");
            v.AddValue("sit", "LANDED");
            v.AddValue("landed", "True");
            v.AddValue("root", "0");
            ConfigNode part = v.AddNode("PART");
            part.AddValue("name", "mk1pod.v2");
            return v;
        }

        /// <summary>
        /// Derives the launch guid (KSP's vessel-level <c>pid</c>, a Guid) that a
        /// recording id's slot carries in the RP quicksave sidecar. DETERMINISTIC, so
        /// the sidecar VESSEL's guid and the injected recording's
        /// <see cref="Recording.RecordedVesselGuid"/> can be made to AGREE.
        ///
        /// <para>
        /// This closes a trap rather than fixing a live failure. Today the B9
        /// recordings carry no <c>recordedVesselGuid</c>, so
        /// <c>QuickloadResumeMatchGuard.LaunchGuidConclusivelyDiffers</c> is
        /// inconclusive (either side unknown returns false) and the pid/name fallback
        /// still matches. The moment a fixture stamps a recorded guid - which any
        /// move toward production shape wants - the previous
        /// <c>Guid.NewGuid()</c>-per-clone stamp would make the two sides
        /// conclusively differ and the resume guard would reject the candidate
        /// outright, with the rejection looking exactly like a product defect. Both
        /// sides now derive from the same recording id.
        /// </para>
        /// </summary>
        public static string DeriveVesselLaunchGuid(string recordingId)
        {
            // 16 deterministic bytes from four salted FNV-1a passes over the id.
            var bytes = new byte[16];
            for (int block = 0; block < 4; block++)
            {
                uint h = StableHashToUint((recordingId ?? "") + ":guid:" + block.ToString(
                    CultureInfo.InvariantCulture));
                bytes[block * 4 + 0] = (byte)(h & 0xFF);
                bytes[block * 4 + 1] = (byte)((h >> 8) & 0xFF);
                bytes[block * 4 + 2] = (byte)((h >> 16) & 0xFF);
                bytes[block * 4 + 3] = (byte)((h >> 24) & 0xFF);
            }
            return new Guid(bytes).ToString("N");
        }

        /// <summary>
        /// Copies the RECORDING_TREE node owning <paramref name="rp"/>'s slots into the
        /// sidecar's ParsekScenario SCENARIO node, marked <c>isActive = True</c> with
        /// <c>activeRecordingId</c> pointing at the focus slot's origin recording -
        /// the shape <c>ParsekScenario.TryRestoreActiveTreeNode</c> reads back. No-op
        /// when no tree node owns any of the RP's slots (a fixture that only wants the
        /// vessel triangle keeps the previous behaviour).
        /// </summary>
        private static void AttachActiveTreeNodeForRp(
            ConfigNode game, RewindPoint rp, IEnumerable<ConfigNode> treeNodes)
        {
            if (game == null || rp == null || treeNodes == null) return;

            string focusRecordingId = null;
            var slotRecordingIds = new List<string>();
            if (rp.ChildSlots != null)
            {
                foreach (var s in rp.ChildSlots)
                {
                    if (s == null || string.IsNullOrEmpty(s.OriginChildRecordingId)) continue;
                    slotRecordingIds.Add(s.OriginChildRecordingId);
                    if (s.SlotIndex == rp.FocusSlotIndex)
                        focusRecordingId = s.OriginChildRecordingId;
                }
            }
            if (slotRecordingIds.Count == 0) return;

            ConfigNode owningTree = null;
            foreach (ConfigNode candidate in treeNodes)
            {
                if (candidate == null) continue;
                if (TreeNodeContainsAnyRecording(candidate, slotRecordingIds))
                {
                    owningTree = candidate;
                    break;
                }
            }
            if (owningTree == null) return;

            ConfigNode scenario = FindOrAddParsekScenarioNode(game);
            string treeId = owningTree.GetValue("id");

            // Drop any same-id RECORDING_TREE the donor save carried so the sidecar
            // does not describe one tree twice.
            if (!string.IsNullOrEmpty(treeId))
            {
                ConfigNode[] existing = scenario.GetNodes("RECORDING_TREE");
                for (int i = 0; i < existing.Length; i++)
                {
                    if (string.Equals(existing[i]?.GetValue("id"), treeId, StringComparison.Ordinal))
                        scenario.nodes.Remove(existing[i]);
                }
            }

            ConfigNode activeNode = owningTree.CreateCopy();
            activeNode.name = "RECORDING_TREE";
            if (!string.IsNullOrEmpty(focusRecordingId))
                SetOrAddValue(activeNode, "activeRecordingId", focusRecordingId);
            SetOrAddValue(activeNode, "isActive", "True");
            scenario.AddNode(activeNode);
        }

        private static bool TreeNodeContainsAnyRecording(
            ConfigNode treeNode, List<string> recordingIds)
        {
            if (treeNode == null) return false;
            ConfigNode[] recs = treeNode.GetNodes("RECORDING");
            for (int i = 0; i < recs.Length; i++)
            {
                string id = recs[i]?.GetValue("recordingId");
                if (string.IsNullOrEmpty(id)) continue;
                for (int j = 0; j < recordingIds.Count; j++)
                {
                    if (string.Equals(id, recordingIds[j], StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        private static ConfigNode FindOrAddParsekScenarioNode(ConfigNode game)
        {
            ConfigNode[] scenarios = game.GetNodes("SCENARIO");
            for (int i = 0; i < scenarios.Length; i++)
            {
                if (string.Equals(scenarios[i]?.GetValue("name"), "ParsekScenario",
                        StringComparison.Ordinal))
                {
                    return scenarios[i];
                }
            }
            ConfigNode added = game.AddNode("SCENARIO");
            added.AddValue("name", "ParsekScenario");
            added.AddValue("scene", "5, 6, 7, 8");
            return added;
        }

        // Overwrite the clone's vessel-level identity and root-part pid so the RP's
        // PidSlotMap / RootPartPidMap resolve this vessel to its slot. The vessel guid
        // is DERIVED from the slot's origin recording id (see DeriveVesselLaunchGuid)
        // rather than random, so it can agree with the recording's recordedVesselGuid;
        // distinct recording ids still give distinct guids, so the per-slot clones do
        // not collide.
        private static void StampVesselIdentity(
            ConfigNode vessel, uint vesselPid, uint rootPid, string vesselName,
            string launchGuid)
        {
            if (vessel == null) return;
            var ic = CultureInfo.InvariantCulture;

            vessel.SetValue("pid",
                string.IsNullOrEmpty(launchGuid) ? Guid.NewGuid().ToString("N") : launchGuid,
                true);
            vessel.SetValue("persistentId", vesselPid.ToString(ic), true);
            vessel.SetValue("name", vesselName, true);

            // Stamp the ROOT part's persistentId (the node the scrub/strip read via
            // vessel "root" index; default 0). Add a PART if the clone somehow has none.
            int rootIndex;
            if (!int.TryParse(vessel.GetValue("root"), NumberStyles.Integer, ic, out rootIndex))
                rootIndex = 0;
            ConfigNode[] parts = vessel.GetNodes("PART");
            ConfigNode rootPart;
            if (parts.Length == 0)
            {
                rootPart = vessel.AddNode("PART");
                rootPart.AddValue("name", "mk1pod.v2");
            }
            else
            {
                if (rootIndex < 0 || rootIndex >= parts.Length) rootIndex = 0;
                rootPart = parts[rootIndex];
            }
            rootPart.SetValue("persistentId", rootPid.ToString(ic), true);
        }

        /// <summary>
        /// Stamps a donor clone as an UNRELATED world vessel: fresh identity (name,
        /// vessel pid, root-part pid, and a launch guid derived from
        /// <paramref name="identitySeed"/> - the caller's per-vessel ROLE key, never
        /// the display name, which two fleet members may deliberately share) plus a
        /// <c>type</c> token. Deliberately does NOT take a slot: the whole point of
        /// these vessels is that no slot map references them.
        /// </summary>
        internal static void StampUnrelatedVesselIdentity(
            ConfigNode vessel, uint vesselPid, uint rootPid, string vesselName,
            string typeToken, string identitySeed)
        {
            if (vessel == null) return;
            StampVesselIdentity(vessel, vesselPid, rootPid, vesselName,
                DeriveVesselLaunchGuid("unrelated:" + (identitySeed ?? vesselName ?? "")));
            if (!string.IsNullOrEmpty(typeToken))
                vessel.SetValue("type", typeToken, true);
        }

        // Reverse map lookup: the (unique) pid whose slot == slotIndex, else 0.
        private static uint ReverseLookupPid(Dictionary<uint, int> map, int slotIndex)
        {
            if (map == null) return 0u;
            foreach (var kv in map)
                if (kv.Value == slotIndex) return kv.Key;
            return 0u;
        }

        private static void SetOrAddValue(ConfigNode node, string name, string value)
        {
            if (node == null) return;
            if (node.HasValue(name)) node.SetValue(name, value);
            else node.AddValue(name, value);
        }

        private static string RemoveExistingScenario(string content)
        {
            // Brace-counting removal: find SCENARIO blocks containing
            // name = ParsekScenario, then track brace depth to find the
            // matching close brace regardless of internal formatting.
            var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var result = new List<string>(lines.Length);
            int i = 0;

            while (i < lines.Length)
            {
                string trimmed = lines[i].TrimStart('\t', ' ');

                // Look for a SCENARIO opening line at indent level 1
                if (trimmed == "SCENARIO" && i + 2 < lines.Length)
                {
                    string nextTrimmed = lines[i + 1].TrimStart('\t', ' ');
                    // Check if next line is open brace and the line after is name = ParsekScenario
                    if (nextTrimmed == "{")
                    {
                        string valueLine = lines[i + 2].TrimStart('\t', ' ');
                        if (valueLine.StartsWith("name = ParsekScenario", StringComparison.Ordinal))
                        {
                            // Found it — skip lines until matching close brace
                            i++; // skip "SCENARIO"
                            int depth = 0;
                            while (i < lines.Length)
                            {
                                string lt = lines[i].TrimStart('\t', ' ');
                                if (lt.StartsWith("{")) depth++;
                                if (lt.StartsWith("}")) depth--;
                                i++;
                                if (depth == 0) break;
                            }
                            continue;
                        }
                    }
                }

                result.Add(lines[i]);
                i++;
            }

            // Preserve original line ending style
            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        /// <summary>
        /// Generates a stable uint from a string via FNV-1a hash.
        /// Used to derive VesselPersistentId from recordingId for synthetic trees.
        /// </summary>
        private static uint StableHashToUint(string input)
        {
            uint hash = 2166136261;
            for (int i = 0; i < input.Length; i++)
            {
                hash ^= input[i];
                hash *= 16777619;
            }
            // Avoid 0 (which means "not set" for VesselPersistentId)
            return hash == 0 ? 1u : hash;
        }

        private void AddSerializedTree(RecordingTree tree, string markerKey = null)
        {
            var treeNode = new ConfigNode("RECORDING_TREE");
            tree.Save(treeNode);
            // Written exactly as production does it (ParsekScenario.SavePendingTreeIfAny
            // / SaveActiveTreeIfAny both AddValue the marker AFTER RecordingTree.Save),
            // so an injected fixture round-trips through the same reader.
            if (!string.IsNullOrEmpty(markerKey))
                treeNode.AddValue(markerKey, "True");
            trees.Add(treeNode);
        }

        private void RegisterV3Builders(IEnumerable<RecordingBuilder> builders)
        {
            if (!useV3Format)
                return;

            foreach (var builder in builders)
                v3Builders.Add(builder);
        }

        private static Recording BuildRecording(RecordingBuilder builder)
        {
            string recordingId = builder.GetRecordingId();

            var rec = new Recording
            {
                RecordingId = recordingId,
                VesselName = builder.GetVesselName(),
                RecordingFormatVersion = builder.GetFormatVersion(),
                RecordingSchemaGeneration = builder.GetSchemaGeneration(),
                VesselPersistentId = builder.GetVesselPersistentIdOverride() ?? StableHashToUint(recordingId),
                RecordedVesselGuid = builder.GetRecordedVesselGuid(),
                // A builder with no flat points (its trajectory is all track sections or orbit
                // segments) leaves the start unset, so the recording's start is its first
                // sample, as production's finalizer sets it; GetStartUT's 0 would make the
                // recording start at UT 0, before anything it recorded.
                // WithExplicitStartUT overrides it (a placed part's start at its placement).
                ExplicitStartUT = !double.IsNaN(builder.GetExplicitStartUTOverride())
                    ? builder.GetExplicitStartUTOverride()
                    : builder.GetPointCount() > 0 ? builder.GetStartUT() : double.NaN,
                ExplicitEndUT = builder.GetEndUT(),
                LoopPlayback = builder.GetLoopPlayback(),
                LoopEndUT = builder.GetLoopEndUT(),
                LaunchSiteName = builder.GetLaunchSiteName(),
                StartSituation = builder.GetStartSituation(),
                LoopIntervalSeconds = builder.GetLoopIntervalSeconds(),
                LoopAnchorVesselId = builder.GetLoopAnchorVesselId(),
                LoopAnchorBodyName = builder.GetLoopAnchorBodyName(),
                PlaybackEnabled = builder.GetPlaybackEnabled(),
                VesselSnapshot = builder.GetVesselSnapshot()?.CreateCopy(),
                GhostVisualSnapshot = builder.GetGhostVisualSnapshot()?.CreateCopy(),
            };
            rec.GhostSnapshotMode = RecordingSidecarStore.DetermineGhostSnapshotMode(rec);
            if (builder.GetSplitRuleVersion() > 0)
                rec.SplitRuleVersion = builder.GetSplitRuleVersion();

            int? ts = builder.GetTerminalState();
            if (ts.HasValue)
                rec.TerminalStateValue = (TerminalState)ts.Value;

            if (builder.GetSpawnedPid() != 0)
            {
                // As the tree codec reads the key back.
                rec.SpawnedVesselPersistentId = builder.GetSpawnedPid();
                rec.VesselSpawned = true;
            }
            if (builder.GetRouteConnectionWindows() != null)
                rec.RouteConnectionWindows = new List<RouteConnectionWindow>(builder.GetRouteConnectionWindows());

            // R7-FIXTURE-GAPS gap 2: opt-in MergeState authoring. Stamping the
            // FIELD (rather than hand-writing a key) is what makes the emitted node
            // the production one - RecordingTree.Save -> RecordingTreeRecordCodec
            // .SaveRewindToStagingMergeState writes `mergeState = <enum name>` and
            // omits it for Immutable, and LoadRecordingFrom parses the same string
            // back with Enum.TryParse. Fixtures that never call WithMergeState keep
            // Recording's own Immutable default and serialize byte-identically.
            MergeState? ms = builder.GetMergeState();
            if (ms.HasValue)
                rec.MergeState = ms.Value;

            double terrainH = builder.GetTerrainHeightAtEnd();
            if (!double.IsNaN(terrainH))
                rec.TerrainHeightAtEnd = terrainH;

            SurfacePosition? terminalPosition = builder.GetTerminalPosition();
            if (terminalPosition.HasValue)
                rec.TerminalPosition = terminalPosition.Value;

            OrbitSegment? terminalOrbit = builder.GetTerminalOrbit();
            if (terminalOrbit.HasValue)
            {
                OrbitSegment o = terminalOrbit.Value;
                rec.TerminalOrbitBody = o.bodyName;
                rec.TerminalOrbitSemiMajorAxis = o.semiMajorAxis;
                rec.TerminalOrbitEccentricity = o.eccentricity;
                rec.TerminalOrbitInclination = o.inclination;
                rec.TerminalOrbitLAN = o.longitudeOfAscendingNode;
                rec.TerminalOrbitArgumentOfPeriapsis = o.argumentOfPeriapsis;
                rec.TerminalOrbitMeanAnomalyAtEpoch = o.meanAnomalyAtEpoch;
                rec.TerminalOrbitEpoch = o.epoch;
            }

            var groups = builder.GetRecordingGroups();
            if (groups != null && groups.Count > 0)
                rec.RecordingGroups = new List<string>(groups);

            if (!string.IsNullOrEmpty(builder.GetSegmentPhase()))
                rec.SegmentPhase = builder.GetSegmentPhase();
            if (!string.IsNullOrEmpty(builder.GetSegmentBodyName()))
                rec.SegmentBodyName = builder.GetSegmentBodyName();

            if (!string.IsNullOrEmpty(builder.GetChainId()))
                rec.ChainId = builder.GetChainId();
            if (builder.GetChainIndex() >= 0)
                rec.ChainIndex = builder.GetChainIndex();
            if (builder.GetChainBranch() > 0)
                rec.ChainBranch = builder.GetChainBranch();

            if (!string.IsNullOrEmpty(builder.GetParentRecordingId()))
                rec.ParentRecordingId = builder.GetParentRecordingId();
            if (!string.IsNullOrEmpty(builder.GetEvaCrewName()))
                rec.EvaCrewName = builder.GetEvaCrewName();

            if (!string.IsNullOrEmpty(builder.GetRewindSaveFileName()))
            {
                rec.RewindSaveFileName = builder.GetRewindSaveFileName();
                rec.RewindReservedFunds = builder.GetRewindReservedFunds();
                rec.RewindReservedScience = builder.GetRewindReservedScience();
                rec.RewindReservedRep = builder.GetRewindReservedRep();
            }

            var controllers = builder.GetControllers();
            if (controllers != null)
                rec.Controllers = new List<ControllerInfo>(controllers);
            var toolUses = builder.GetToolUses();
            if (toolUses != null)
                rec.ToolUses = new List<ToolUse>(toolUses);
            var deltaVSnapshots = builder.GetDeltaVSnapshots();
            if (deltaVSnapshots != null && deltaVSnapshots.Count > 0)
                rec.DeltaVSnapshots = new List<DeltaVSnapshot>(deltaVSnapshots);
            rec.ScienceDataMoves = ScienceDataMoveList.Copy(builder.GetScienceDataMoves());
            rec.CrewSeatings = CrewSeatingList.Copy(builder.GetCrewSeatings());
            rec.CrewTakenOutAlive = CrewTakenOutList.Copy(builder.GetCrewTakenOut());
            rec.IsDebris = builder.GetIsDebris();
            // v13 debris parent-anchor contract: stamp adjacent to IsDebris
            // so cloned/merged/serialized synthetic debris recordings carry the
            // contract through every code path the recorder writes for live debris.
            // Recording.ApplyParentAnchorContract no-ops on non-debris, so this
            // assignment is safe even when the builder didn't call AsDebris().
            Recording.ApplyParentAnchorContract(rec, builder.GetParentAnchorRecordingId());

            return rec;
        }
    }

    /// <summary>
    /// The mutable RP-quicksave scene handed to
    /// <see cref="ScenarioWriter.RewindPointWorldAuthor"/>: the
    /// <c>FLIGHTSTATE</c> being written, the donor VESSEL the slots were cloned
    /// from, and copies of the donor save's own vessels that the slot rewrite
    /// removed.
    ///
    /// <para>
    /// Exists so a preservation fixture can add UNRELATED vessels without
    /// reaching into <see cref="ScenarioWriter"/>'s private stamping helpers, and
    /// without hand-authoring a loadable KSP <c>VESSEL</c> node from nothing -
    /// which is precisely the fixture heroics that produce a save KSP silently
    /// refuses to instantiate. Everything it adds is a CLONE of a real vessel from
    /// the host save, re-stamped.
    /// </para>
    /// </summary>
    public sealed class RewindPointQuicksaveWorld
    {
        private readonly ConfigNode flightState;
        private readonly ConfigNode donorVessel;
        private readonly List<ConfigNode> removedDonorVessels;

        internal RewindPointQuicksaveWorld(
            RewindPoint rewindPoint, ConfigNode flightState, ConfigNode donorVessel,
            List<ConfigNode> removedDonorVessels)
        {
            RewindPoint = rewindPoint;
            this.flightState = flightState;
            this.donorVessel = donorVessel;
            this.removedDonorVessels = removedDonorVessels ?? new List<ConfigNode>();
        }

        /// <summary>The rewind point whose quicksave is being written.</summary>
        public RewindPoint RewindPoint { get; }

        /// <summary>
        /// The <c>FLIGHTSTATE</c> being written. When the author runs it holds exactly
        /// the per-slot VESSEL nodes, so an author may re-situate or de-crew a slot clone
        /// (the <c>rewind-readback</c> preset parks its clones in orbit); anything it
        /// ADDS must go through the append helpers so the focus ordinal stays put.
        /// </summary>
        public ConfigNode FlightState => flightState;

        /// <summary>
        /// Copies of the donor save's own <c>VESSEL</c> nodes, in save order, as
        /// they stood before the slot rewrite removed them.
        /// </summary>
        public IReadOnlyList<ConfigNode> RemovedDonorVessels => removedDonorVessels;

        /// <summary>
        /// Re-admits a donor vessel verbatim (identity, orbit, parts, and any
        /// <c>DISCOVERY</c> node intact). Returns the node actually added, or null
        /// when <paramref name="donor"/> is null.
        /// </summary>
        public ConfigNode ReadmitDonorVessel(ConfigNode donor)
        {
            if (donor == null) return null;
            return flightState.AddNode(donor.CreateCopy());
        }

        /// <summary>
        /// Every re-admitted donor vessel whose <c>type</c> value equals
        /// <paramref name="typeToken"/>. Returns the count admitted.
        /// </summary>
        public int ReadmitDonorVesselsOfType(string typeToken)
        {
            int admitted = 0;
            for (int i = 0; i < removedDonorVessels.Count; i++)
            {
                ConfigNode donor = removedDonorVessels[i];
                if (donor == null) continue;
                if (!string.Equals(donor.GetValue("type"), typeToken, StringComparison.Ordinal))
                    continue;
                if (ReadmitDonorVessel(donor) != null) admitted++;
            }
            return admitted;
        }

        /// <summary>
        /// Clones the donor command vessel into an unrelated vessel of
        /// <paramref name="typeToken"/> under a fresh identity, parked in a circular
        /// orbit of <paramref name="orbitSemiMajorAxis"/> metres about the donor's own
        /// reference body when that is positive, otherwise left in the donor's
        /// situation.
        ///
        /// <para>
        /// The pid pair must be OUTSIDE the rewind point's
        /// <see cref="RewindPoint.PidSlotMap"/> / <see cref="RewindPoint.RootPartPidMap"/>
        /// - that is what makes the vessel "unrelated" to the classifier under test.
        /// Callers derive them from a ROLE key so the fixture and its assertions share
        /// one source.
        /// </para>
        ///
        /// <para>
        /// <paramref name="identitySeed"/> seeds the KSP vessel-level <c>pid</c> guid
        /// and MUST be unique per vessel. It is a separate parameter from
        /// <paramref name="name"/> on purpose: a name-seeded guid collides the moment
        /// two fleet members deliberately share a name, which is exactly the shape a
        /// name-collision regression fixture wants (a Probe and a Debris both called
        /// after the re-flown craft), and two VESSEL nodes carrying one guid is a save
        /// KSP resolves by regenerating one of them.
        /// </para>
        /// </summary>
        public ConfigNode AddUnrelatedClonedVessel(
            string name, string typeToken, string identitySeed,
            uint persistentId, uint rootPartPersistentId,
            double orbitSemiMajorAxis = 0.0)
        {
            if (donorVessel == null) return null;
            var ic = CultureInfo.InvariantCulture;

            ConfigNode vessel = flightState.AddNode(donorVessel.CreateCopy());
            ScenarioWriter.StampUnrelatedVesselIdentity(
                vessel, persistentId, rootPartPersistentId, name, typeToken, identitySeed);

            if (orbitSemiMajorAxis > 0.0)
            {
                // ORBITING + a circular ORBIT keeps the clone well outside the
                // physics bubble, so a co-located landed pile can never kraken the
                // very scene the preservation cells are reading.
                vessel.SetValue("sit", "ORBITING", true);
                vessel.SetValue("landed", "False", true);
                vessel.SetValue("splashed", "False", true);
                vessel.SetValue("landedAt", "", true);
                vessel.SetValue("displaylandedAt", "", true);
                vessel.SetValue("launchedFrom", "", true);
                ConfigNode orbit = vessel.GetNode("ORBIT") ?? vessel.AddNode("ORBIT");
                orbit.SetValue("SMA", orbitSemiMajorAxis.ToString("R", ic), true);
                orbit.SetValue("ECC", "0.001", true);
                orbit.SetValue("INC", "0", true);
                orbit.SetValue("LPE", "0", true);
                orbit.SetValue("LAN", "0", true);
                orbit.SetValue("MNA", "0", true);
                orbit.SetValue("EPH", "0", true);
            }
            return vessel;
        }
    }
}
