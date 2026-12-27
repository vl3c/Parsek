using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    // The Missions window keeps its derived per-tree data across frames and drops it only when
    // something it is built from moves (todo MISSIONS-WINDOW-REBUILDS-EVERY-FRAME). Each input
    // gets a cell proving a change to it drops the cache; the live-tree cells prove the tree the
    // flight records into is rebuilt every frame while the others stay cached.
    [Collection("Sequential")]
    public class MissionViewCacheTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionViewCacheTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Rec(string id, string name, int points)
        {
            var rec = new Recording { RecordingId = id, VesselName = name };
            for (int i = 0; i < points; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 100 + i, bodyName = "Kerbin" });
            return rec;
        }

        private static RecordingTree Tree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs) tree.Recordings[r.RecordingId] = r;
            return tree;
        }

        private static MissionViewCacheKey Key(int fingerprint = 5)
            => new MissionViewCacheKey
            {
                StateVersion = 1,
                SupersedeVersion = 2,
                NameVersion = 3,
                MissionSignature = 4,
                Calendar = GameCalendar.StockKerbin,
                TreesFingerprint = fingerprint,
            };

        // ---- the key ----

        // catches: a steady frame dropping the caches (the per-frame rebuild coming back).
        [Fact]
        public void SameInputs_NothingMoved()
        {
            Assert.Null(MissionViewCachePolicy.DescribeChange(true, Key(), Key()));
        }

        // catches: an unprimed cache being trusted on its first frame.
        [Fact]
        public void FirstCheck_AlwaysBuilds()
        {
            Assert.Equal("first", MissionViewCachePolicy.DescribeChange(false, Key(), Key()));
        }

        // catches: any one input dropped from the key (a stale view after that input changes).
        [Theory]
        [InlineData("state-version")]
        [InlineData("supersede-version")]
        [InlineData("vessel-names")]
        [InlineData("mission-names")]
        [InlineData("calendar")]
        [InlineData("tree-content")]
        public void EachInputMoving_DropsTheCaches(string part)
        {
            MissionViewCacheKey before = Key();
            MissionViewCacheKey after = Key();
            switch (part)
            {
                case "state-version": after.StateVersion++; break;
                case "supersede-version": after.SupersedeVersion++; break;
                case "vessel-names": after.NameVersion++; break;
                case "mission-names": after.MissionSignature++; break;
                case "calendar": after.Calendar = GameCalendar.StockEarth; break;
                case "tree-content": after.TreesFingerprint++; break;
            }
            Assert.False(before.Equals(after));
            Assert.Equal(part, MissionViewCachePolicy.DescribeChange(true, before, after));
        }

        [Fact]
        public void TwoInputsMoving_NamesBoth()
        {
            MissionViewCacheKey after = Key();
            after.StateVersion++;
            after.TreesFingerprint++;
            Assert.Equal("state-version,tree-content", MissionViewCachePolicy.DescribeChange(true, Key(), after));
        }

        // ---- the tree fingerprint ----

        private static int Fp(RecordingTree tree, RecordingTree live = null)
            => MissionsWindowUI.TreesFingerprint(new List<RecordingTree> { tree }, live);

        // catches: a committed tree's content moving with no StateVersion step (a trim, a
        // finalized tail, a terminal state) and the window drawing the old view.
        [Theory]
        [InlineData("point")]
        [InlineData("orbit-segment")]
        [InlineData("track-section")]
        [InlineData("part-event")]
        [InlineData("terminal-state")]
        [InlineData("recording")]
        [InlineData("branch-point")]
        public void TreeContentChange_MovesTheFingerprint(string change)
        {
            Recording rec = Rec("r1", "Kerbal X", 3);
            RecordingTree tree = Tree("T", rec);
            int before = Fp(tree);
            Assert.Equal(before, Fp(tree));
            switch (change)
            {
                case "point": rec.Points.Add(new TrajectoryPoint { ut = 200 }); break;
                case "orbit-segment": rec.OrbitSegments.Add(new OrbitSegment { startUT = 200, endUT = 300 }); break;
                case "track-section": rec.TrackSections.Add(new TrackSection()); break;
                case "part-event": rec.PartEvents.Add(new PartEvent()); break;
                case "terminal-state": rec.TerminalStateValue = TerminalState.Landed; break;
                case "recording": tree.Recordings["r2"] = Rec("r2", "Probe", 1); break;
                case "branch-point": tree.BranchPoints.Add(new BranchPoint { Id = "bp" }); break;
            }
            Assert.NotEqual(before, Fp(tree));
        }

        [Fact]
        public void TreeAddedOrRenamed_MovesTheFingerprint()
        {
            RecordingTree a = Tree("A", Rec("a1", "A", 2));
            RecordingTree b = Tree("B", Rec("b1", "B", 2));
            int one = MissionsWindowUI.TreesFingerprint(new List<RecordingTree> { a }, null);
            int two = MissionsWindowUI.TreesFingerprint(new List<RecordingTree> { a, b }, null);
            Assert.NotEqual(one, two);
            int before = Fp(a);
            a.Id = "A2";
            Assert.NotEqual(before, Fp(a));
        }

        // catches: the live tree's every new sample dropping every mission's cache, which would
        // bring the per-frame rebuild back for the whole window during a flight.
        [Fact]
        public void LiveTree_SamplesDoNotMoveTheFingerprint_ButItsShapeDoes()
        {
            Recording rec = Rec("r1", "Kerbal X", 3);
            RecordingTree tree = Tree("T", rec);
            int before = Fp(tree, live: tree);
            rec.Points.Add(new TrajectoryPoint { ut = 200 });
            rec.PartEvents.Add(new PartEvent());
            rec.TerminalStateValue = TerminalState.Orbiting;
            Assert.Equal(before, Fp(tree, live: tree));

            tree.BranchPoints.Add(new BranchPoint { Id = "dock" });
            Assert.NotEqual(before, Fp(tree, live: tree));
        }

        // catches: a tree that stops being live keeping the view built from its last live frame
        // while its content counts change (they join the fingerprint once it is not live).
        [Fact]
        public void TreeLeavingLive_ItsContentCountsAgain()
        {
            Recording rec = Rec("r1", "Kerbal X", 3);
            RecordingTree tree = Tree("T", rec);
            Assert.NotEqual(Fp(tree, live: tree), Fp(tree, live: null));
        }

        // catches: a copy-on-write clone (same id, other object) read as the drawn tree, which
        // would rebuild the unchanging committed original every frame.
        [Fact]
        public void DrawnLiveTree_IsTheLiveObjectOnlyWhenItIsInTheCommittedList()
        {
            RecordingTree committed = Tree("T", Rec("r1", "Kerbal X", 3));
            RecordingTree clone = Tree("T", Rec("r1", "Kerbal X", 3));
            var trees = new List<RecordingTree> { committed };
            Assert.Null(MissionsWindowUI.DrawnLiveTree(trees, null));
            Assert.Null(MissionsWindowUI.DrawnLiveTree(trees, clone));
            Assert.Same(committed, MissionsWindowUI.DrawnLiveTree(trees, committed));
            Assert.Null(MissionsWindowUI.DrawnLiveTree(null, committed));
        }

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        // catches: the per-frame key check allocating (boxing a struct enumerator, a LINQ walk),
        // which would trade the rebuild garbage for a smaller per-frame stream.
        [Fact]
        public void TreesFingerprint_AllocatesNothing()
        {
            if (AllocatedBytesMethod == null)
                return;
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);
            var trees = new List<RecordingTree>();
            for (int t = 0; t < 20; t++)
                trees.Add(Tree("T" + t, Rec("a" + t, "A", 4), Rec("b" + t, "B", 2)));
            MissionsWindowUI.TreesFingerprint(trees, trees[3]);
            long before = allocated();
            for (int i = 0; i < 100; i++)
                MissionsWindowUI.TreesFingerprint(trees, trees[3]);
            Assert.Equal(0L, allocated() - before);
        }

        [Fact]
        public void ResetLine_IsInvariantAndNamesTheReason()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                MissionViewCacheKey key = Key();
                key.StateVersion = 12345;
                string line = MissionViewCachePolicy.FormatResetLine("state-version", key, 1200, 3400, null);
                Assert.Equal("Missions view caches rebuilt: reason=state-version stateVersion=12345 " +
                    "supersedeVersion=2 nameVersion=3 trees=1200 dropped=3400 liveTree=none", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        // ---- the window ----

        private MissionsWindowUI Window(Func<RecordingTree> live = null)
        {
            var ui = new MissionsWindowUI(null);
            ui.FrameCountOverrideForTesting = 1;
            ui.LiveActiveTreeProviderForTesting = live ?? (() => null);
            return ui;
        }

        // catches: the kept mission order standing still while one of its inputs moves.
        [Fact]
        public void Window_MissionOrder_FollowsEachInput()
        {
            Recording early = Rec("r1", "Early", 3), late = Rec("r2", "Late", 3);
            for (int i = 0; i < 3; i++)
                late.Points[i] = new TrajectoryPoint { ut = 900 + i, bodyName = "Kerbin" };
            var trees = new List<RecordingTree> { Tree("T1", early), Tree("T2", late) };
            foreach (RecordingTree t in trees) RecordingStore.AddCommittedTreeForTesting(t);
            var missions = new List<Mission>
            {
                new Mission { Id = "m1", TreeId = "T1", Name = "Beta" },
                new Mission { Id = "m2", TreeId = "T2", Name = "Alpha" },
            };
            MissionsWindowUI ui = Window();
            int frame = 1;
            List<(Mission mission, int index)> Order()
            {
                ui.FrameCountOverrideForTesting = ++frame;
                List<(Mission mission, int index)> order = ui.GetSortedMissionRows(missions, trees);
                // A window that never drew has nothing kept, so its answer is the new one.
                MissionsWindowUI fresh = Window();
                fresh.SortColumnIndexForTesting = ui.SortColumnIndexForTesting;
                fresh.SortAscendingForTesting = ui.SortAscendingForTesting;
                Assert.Equal(fresh.GetSortedMissionRows(missions, trees), order);
                return order;
            }

            List<(Mission mission, int index)> first = Order();
            Assert.Equal(2, first.Count);
            Assert.Same(first, Order());

            foreach (Action change in new Action[]
                     {
                         () => ui.SortAscendingForTesting = !ui.SortAscendingForTesting,
                         () => ui.SortColumnIndexForTesting = (int)MissionsWindowUI.MissionSortColumn.Name,
                         () => missions[0].Name = "Aaron",
                         () => ui.SortColumnIndexForTesting = (int)MissionsWindowUI.MissionSortColumn.StartTime,
                         () => { early.Points.Clear(); early.Points.Add(new TrajectoryPoint { ut = 5000 }); },
                         () => missions.Add(new Mission { Id = "m3", TreeId = "T1", Name = "Clone" }),
                         () => missions[2].TreeId = "T2",
                         () => missions[2].TreeId = "gone",
                         () => trees.Reverse(),
                         () => trees.RemoveAt(0),
                     })
            {
                List<(Mission mission, int index)> before = Order();
                change();
                Assert.NotSame(before, Order());
            }
        }

        // catches: the window still rebuilding a steady mission every frame.
        [Fact]
        public void Window_SteadyTree_KeepsItsViewAcrossFrames()
        {
            RecordingTree tree = Tree("T", Rec("r1", "Kerbal X", 3));
            RecordingStore.AddCommittedTreeForTesting(tree);
            MissionsWindowUI ui = Window();

            var first = ui.GetMissionViewForTesting(tree);
            var roots = ui.GetCompositionRootsForTesting(tree);
            ui.FrameCountOverrideForTesting = 2;
            Assert.Same(first.structure, ui.GetMissionViewForTesting(tree).structure);
            Assert.Same(roots, ui.GetCompositionRootsForTesting(tree));
            ui.FrameCountOverrideForTesting = 500;
            Assert.Same(first.structure, ui.GetMissionViewForTesting(tree).structure);
            Assert.Contains(logLines, l => l.Contains("[Mission]")
                && l.Contains("Missions view caches rebuilt: reason=first"));
        }

        // catches: one of the window's real inputs not reaching the key it builds each frame.
        [Theory]
        [InlineData("state-version")]
        [InlineData("tree-content")]
        [InlineData("vessel-names")]
        [InlineData("mission-names")]
        [InlineData("calendar")]
        public void Window_EachInputMoving_RebuildsTheView(string part)
        {
            Recording rec = Rec("r1", "Kerbal X", 3);
            RecordingTree tree = Tree("T", rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            MissionStore.EnsureDefaultsForTrees(new[] { tree });
            MissionsWindowUI ui = Window();
            var first = ui.GetMissionViewForTesting(tree);
            var roots = ui.GetCompositionRootsForTesting(tree);
            ParsekLog.ResetRateLimitsForTesting();

            switch (part)
            {
                case "state-version": RecordingStore.BumpStateVersion(); break;
                case "tree-content": rec.Points.Add(new TrajectoryPoint { ut = 500 }); break;
                case "vessel-names": DisplayNames.NoteChanged("test", "cache"); break;
                case "mission-names": MissionStore.Missions[0].Name = "Renamed"; break;
                case "calendar": ParsekTimeFormat.KerbinTimeOverrideForTesting = false; break;
            }

            // Same frame: the key is checked once per frame, so the frame's passes agree.
            Assert.Same(first.structure, ui.GetMissionViewForTesting(tree).structure);

            ui.FrameCountOverrideForTesting = 2;
            Assert.NotSame(first.structure, ui.GetMissionViewForTesting(tree).structure);
            Assert.NotSame(roots, ui.GetCompositionRootsForTesting(tree));
            Assert.Contains(logLines, l => l.Contains("Missions view caches rebuilt: reason=" + part));
        }

        // catches: the committed tree the live flight records into being drawn from a stale
        // cache, and its rebuild dropping the other missions' caches with it.
        [Fact]
        public void Window_LiveCommittedTree_RebuildsEveryFrame_OthersStayCached()
        {
            Recording liveRec = Rec("l1", "Live", 3);
            RecordingTree live = Tree("L", liveRec);
            RecordingTree other = Tree("O", Rec("o1", "Other", 3));
            RecordingStore.AddCommittedTreeForTesting(live);
            RecordingStore.AddCommittedTreeForTesting(other);
            MissionsWindowUI ui = Window(() => live);

            var liveFirst = ui.GetMissionViewForTesting(live);
            var otherFirst = ui.GetMissionViewForTesting(other);
            ui.FrameCountOverrideForTesting = 2;
            liveRec.Points.Add(new TrajectoryPoint { ut = 900 });
            var liveSecond = ui.GetMissionViewForTesting(live);
            Assert.NotSame(liveFirst.structure, liveSecond.structure);
            Assert.Same(otherFirst.structure, ui.GetMissionViewForTesting(other).structure);
            // Within one frame the live tree is built once.
            Assert.Same(liveSecond.structure, ui.GetMissionViewForTesting(live).structure);
            Assert.Contains(logLines, l => l.Contains("Missions view caches: live tree L is rebuilt every frame"));
        }

        // catches: a copy-on-write clone being recorded into, read as a reason to rebuild the
        // committed original (which does not change) every frame.
        [Fact]
        public void Window_LiveCloneOfACommittedTree_LeavesTheOriginalCached()
        {
            RecordingTree committed = Tree("T", Rec("r1", "Kerbal X", 3));
            RecordingTree clone = Tree("T", Rec("r1", "Kerbal X", 3));
            RecordingStore.AddCommittedTreeForTesting(committed);
            MissionsWindowUI ui = Window(() => clone);

            var first = ui.GetMissionViewForTesting(committed);
            ui.FrameCountOverrideForTesting = 2;
            clone.Recordings["r1"].Points.Add(new TrajectoryPoint { ut = 900 });
            Assert.Same(first.structure, ui.GetMissionViewForTesting(committed).structure);
        }
    }
}
