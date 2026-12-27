using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LIST-WINDOW-HITCH-EVERY-5-S: the Recordings tab keeps its folder tree between passes.
    /// A kept tree equals one built from scratch after a change to any field of a recording, to the
    /// folder hierarchy, a mission tree, the supersede rows, the sort or the clock, and a pass with
    /// nothing changed allocates next to nothing.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingsTreeModelTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static);

        private readonly RecordingsTableUI ui;
        private readonly RecordingsTableUI.TreeModel kept = new RecordingsTableUI.TreeModel();
        private readonly List<RecordingSupersedeRelation> supersedes = new List<RecordingSupersedeRelation>();
        private readonly List<RecordingRewindRetirement> retirements = new List<RecordingRewindRetirement>();
        private IReadOnlyList<Recording> committed;
        private int[] sorted;
        private RecordingsTableUI.SortColumn column = RecordingsTableUI.SortColumn.LaunchTime;
        private bool ascending = true;
        private double now = RealCareerShape.NowUT;
        private double? filterMin, filterMax;

        public RecordingsTreeModelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Reset();
            RealCareerShape.Install(1);
            // A row and a chain outside every folder, which the career has none of.
            Add("loose", null, -1, 900);
            Add("pieceA", "looseChain", 0, 950);
            Add("pieceB", "looseChain", 1, 980);
            committed = RecordingStore.CommittedRecordings;
            sorted = RecordingsTableUI.BuildSortedIndices(committed, column, ascending, now);
            ui = new RecordingsTableUI(null);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        private static void Add(string id, string chain, int chainIndex, double start)
        {
            var rec = new Recording { RecordingId = id, VesselName = "Vessel " + id, ChainId = chain, ChainIndex = chainIndex };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = start + 20, bodyName = "Kerbin" });
            RecordingStore.AddCommittedInternal(rec);
        }

        private bool Refresh(RecordingsTableUI.TreeModel model)
            => RecordingsTableUI.RefreshTree(model, committed, sorted, column, ascending, now, filterMin, filterMax, supersedes, retirements);

        // Everything the drawing code reads from a tree.
        private string Dump(RecordingsTableUI.TreeModel model)
        {
            var sb = new StringBuilder();
            foreach (RecordingsTableUI.RootDrawItem item in model.RootItems)
                sb.Append(item.ItemType).Append('|').Append(item.SortKey.ToString("R", IC)).Append('|')
                    .Append(item.SortName).Append('|').Append(item.GroupName).Append('|')
                    .Append(item.ChainId).Append('|').Append(item.RecIdx).Append('\n');
            foreach (KeyValuePair<string, List<int>> chain in model.Chains.OrderBy(c => c.Key, StringComparer.Ordinal))
                sb.Append("chain ").Append(chain.Key).Append('=').Append(string.Join(",", chain.Value)).Append('\n');
            var names = new HashSet<string>(model.FolderRecordings.Keys);
            foreach (KeyValuePair<string, List<string>> parent in model.FolderChildren)
            {
                names.Add(parent.Key);
                names.UnionWith(parent.Value);
                sb.Append("under ").Append(parent.Key).Append('=').Append(string.Join(",", parent.Value)).Append('\n');
            }
            foreach (string name in names.OrderBy(n => n, StringComparer.Ordinal))
            {
                RecordingsTableUI.TreeModel.Folder folder = ui.GetFolder(model, name, committed);
                sb.Append("folder ").Append(RecordingsTableUI.FolderHeaderLabel(folder, name, null, "v")).Append('|')
                    .Append(folder.TimeTargetKey).Append('|').Append(folder.TimeTargetSubject).Append('|')
                    .Append(string.Join(",", folder.Descendants.OrderBy(i => i))).Append('|')
                    .Append(string.Join(",", folder.LoopScope.OrderBy(i => i))).Append('|')
                    .Append(folder.AbsorbedRootMembers == null ? "-" : string.Join(",", folder.AbsorbedRootMembers))
                    .Append('\n');
                if (folder.Blocks != null)
                    foreach (object block in folder.Blocks) DumpFields(block, sb);
            }
            return sb.ToString();
        }

        private static void DumpFields(object value, StringBuilder sb)
        {
            foreach (FieldInfo field in value.GetType().GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object v = field.GetValue(value);
                sb.Append(field.Name).Append('=').Append(v is IEnumerable list && !(v is string)
                    ? string.Join(",", list.Cast<object>()) : Convert.ToString(v, IC)).Append(' ');
            }
            sb.Append('\n');
        }

        /// <summary>True when the kept tree had to be built again; it equals a new one either way.</summary>
        private bool AssertKeptEqualsNew(string what)
        {
            bool rebuilt = Refresh(kept);
            var fresh = new RecordingsTableUI.TreeModel();
            Assert.True(Refresh(fresh));
            string expected = Dump(fresh), actual = Dump(kept);
            Assert.True(expected == actual, what + " changed what the tab lists, but the kept tree is still the old one");
            return rebuilt;
        }

        [Fact]
        public void NothingChanged_KeepsTheTree()
        {
            Assert.True(AssertKeptEqualsNew("first pass"));
            RecordingsTableUI.TreeModel.Folder folder = ui.GetFolder(kept, kept.FolderRecordings.Keys.First(), committed);
            Assert.False(AssertKeptEqualsNew("nothing"));
            Assert.Same(folder, ui.GetFolder(kept, kept.FolderRecordings.Keys.First(), committed));
            // The clock alone moves no order but the Status one.
            now += 1000;
            Assert.False(AssertKeptEqualsNew("the clock"));
        }

        public static IEnumerable<object[]> Columns()
            => Enum.GetNames(typeof(RecordingsTableUI.SortColumn)).Select(c => new object[] { c });

        // catches: the tree reading a field of a recording that its inputs do not list.
        [Theory]
        [MemberData(nameof(Columns))]
        public void EveryFieldOfARecording_ReachesTheKeptTree(string sortColumn)
        {
            column = (RecordingsTableUI.SortColumn)Enum.Parse(typeof(RecordingsTableUI.SortColumn), sortColumn);
            Refresh(kept);
            Recording grouped = committed.First(r => r.RecordingGroups?.Count > 0 && string.IsNullOrEmpty(r.ChainId));
            Recording inChain = committed.First(r => r.RecordingGroups?.Count > 0 && !string.IsNullOrEmpty(r.ChainId));
            int changes = 0, rebuilt = 0;
            foreach (Recording rec in new[] { grouped, inChain, committed[committed.Count - 3], committed[committed.Count - 1] })
                foreach (KeyValuePair<string, Action> change in RecordingFieldChanges.Of(rec, inChain))
                {
                    changes++;
                    change.Value();
                    if (AssertKeptEqualsNew(rec.RecordingId + "." + change.Key)) rebuilt++;
                }
            Assert.True(changes > 200, "only " + changes + " field changes were tried");
            Assert.True(rebuilt >= 30 && rebuilt < changes, rebuilt + " of " + changes + " changes rebuilt the tree");
        }

        [Fact]
        public void EveryOtherInput_ReachesTheKeptTree()
        {
            Refresh(kept);
            string folderA = kept.FolderRecordings.Keys.OrderBy(n => n, StringComparer.Ordinal).First();
            RecordingTree tree = RecordingStore.CommittedTrees.First(t => !string.IsNullOrEmpty(t.AutoGeneratedRootGroupName)
                && t.Recordings.Values.Any(r => r.ChainId != t.Recordings[t.RootRecordingId].ChainId));
            var changes = new Dictionary<string, Action>
            {
                ["sort direction"] = () => ascending = false,
                ["sort column"] = () => column = RecordingsTableUI.SortColumn.Name,
                ["row order"] = () => sorted = sorted.Reverse().ToArray(),
                ["filter from"] = () => filterMin = 500000,
                ["filter to"] = () => filterMax = 1500000,
                ["filter off"] = () => filterMin = filterMax = null,
                ["folder moved"] = () => GroupHierarchyStore.groupParents[folderA] = "A new parent",
                ["folder parent renamed"] = () => GroupHierarchyStore.groupParents[folderA] = "Another parent",
                ["empty folder"] = () => GroupHierarchyStore.groupParents["No recordings"] = "Another parent",
                ["folder moved out"] = () => GroupHierarchyStore.groupParents.Remove(folderA),
                ["supersede row"] = () => supersedes.Add(new RecordingSupersedeRelation
                    { OldRecordingId = "loose", NewRecordingId = "pieceA" }),
                ["supersede target"] = () => supersedes[0].OldRecordingId = "pieceB",
                ["supersede gone"] = () => supersedes.Clear(),
                ["retirement"] = () => retirements.Add(new RecordingRewindRetirement { RecordingId = "loose" }),
                ["retirement gone"] = () => retirements.Clear(),
                ["mission folder"] = () => tree.AutoGeneratedRootGroupName = "No such folder",
                ["mission root"] = () => tree.RootRecordingId = tree.Recordings.Values.First(r =>
                    r.ChainId != tree.Recordings[tree.RootRecordingId].ChainId).RecordingId,
                ["new recording"] = () => Add("late", null, -1, 1000),
            };
            foreach (KeyValuePair<string, Action> change in changes)
            {
                change.Value();
                if (change.Key == "new recording")
                    sorted = RecordingsTableUI.BuildSortedIndices(committed, column, ascending, now);
                Assert.True(AssertKeptEqualsNew(change.Key), change.Key + " did not rebuild the kept tree");
            }
        }

        [Fact]
        public void StatusOrder_FollowsTheClock()
        {
            column = RecordingsTableUI.SortColumn.Status;
            Recording loose = committed.First(r => r.RecordingId == "loose");
            now = loose.StartUT - 1;
            Refresh(kept);
            foreach (double at in new[] { loose.StartUT + 1, loose.EndUT + 1 })
            {
                now = at;
                Assert.True(AssertKeptEqualsNew("the clock at " + at.ToString("R", IC)));
            }
        }

        [Fact]
        public void HeaderLabel_FollowsTheArrowAndTheParent()
        {
            var folder = new RecordingsTableUI.TreeModel.Folder { Descendants = new HashSet<int> { 1, 2 } };
            string open = RecordingsTableUI.FolderHeaderLabel(folder, "Kerbal X / Debris", null, "v");
            Assert.Same(open, RecordingsTableUI.FolderHeaderLabel(folder, "Kerbal X / Debris", null, "v"));
            Assert.NotEqual(open, RecordingsTableUI.FolderHeaderLabel(folder, "Kerbal X / Debris", null, ">"));
            Assert.NotEqual(open, RecordingsTableUI.FolderHeaderLabel(folder, "Kerbal X / Debris", "Kerbal X", "v"));
            Assert.Equal(open, RecordingsTableUI.FolderHeaderLabel(folder, "Kerbal X / Debris", null, "v"));
        }

        // catches: the per-pass garbage coming back (560 KB for this career's shape at five copies).
        [Fact]
        public void SteadyPass_AllocatesNextToNothing()
        {
            Refresh(kept);
            List<string> names = kept.FolderRecordings.Keys.ToList();
            foreach (string name in names) RecordingsTableUI.FolderHeaderLabel(ui.GetFolder(kept, name, committed), name, null, "v");
            Assert.False(Refresh(kept));
            if (AllocatedBytesMethod == null) return; // the Windows test host has no counter
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);
            allocated();
            long before = allocated();
            for (int pass = 0; pass < 10; pass++)
            {
                Refresh(kept);
                for (int i = 0; i < names.Count; i++)
                    RecordingsTableUI.FolderHeaderLabel(ui.GetFolder(kept, names[i], committed), names[i], null, "v");
            }
            long bytes = (allocated() - before) / 10;
            Assert.True(bytes < 1024, bytes + " bytes a steady pass");
        }
    }

    /// <summary>One change to each plain field of a recording, in declaration order.</summary>
    internal static class RecordingFieldChanges
    {
        internal static IEnumerable<KeyValuePair<string, Action>> Of(Recording rec, Recording other)
        {
            foreach (FieldInfo field in typeof(Recording).GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                // A memo on the recording checks its own inputs; a wrong one is not a changed input.
                if (field.IsInitOnly || field.Name.Contains("Cache")) continue;
                foreach (object value in Values(field, rec, other))
                    yield return new KeyValuePair<string, Action>(
                        field.Name + "=" + Convert.ToString(value, CultureInfo.InvariantCulture),
                        () => field.SetValue(rec, value));
            }
        }

        private static IEnumerable<object> Values(FieldInfo field, Recording rec, Recording other)
        {
            Type type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            if (type == typeof(string))
            {
                // Another recording's value joins the two; an unknown one parts them.
                object theirs = field.GetValue(other);
                if (field.Name != nameof(Recording.RecordingId) && theirs != null) yield return theirs;
                yield return "changed " + field.Name;
                if (field.Name != nameof(Recording.RecordingId)) yield return null;
            }
            else if (type == typeof(bool)) yield return !(field.GetValue(rec) as bool? ?? false);
            else if (type == typeof(int)) yield return (field.GetValue(rec) as int? ?? 0) + 1;
            else if (type == typeof(uint))
            {
                yield return field.GetValue(other);
                yield return 987654u;
            }
            else if (type == typeof(double)) yield return 1234567.5;
            else if (type.IsEnum)
                foreach (object value in Enum.GetValues(type)) yield return value;
            else if (type == typeof(List<string>))
            {
                yield return new List<string> { "Changed list" };
                yield return new List<string> { "Changed list", "Second entry" };
                yield return null;
            }
        }
    }
}
