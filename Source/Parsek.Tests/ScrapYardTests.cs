using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SCRAPYARD-PARTS-LOST-AFTER-A-REWIND: ScrapYard's used parts and build counts follow the
    /// timeline. The mod here is a fake with the member names and the rules of ScrapYard
    /// 2.2.2.1, driven through the real binding, adapters and keeper.
    /// </summary>
    [Collection("Sequential")]
    public class ScrapYardTests : IDisposable
    {
        // ---- the fake mod ----

        public class FakeTrackerModule
        {
            public int TimesRecovered { get; set; }
        }

        public class FakePart
        {
            private string name = "";
            public string Name => name;
            public uint ID { get; set; }
            public FakeTrackerModule TrackerModule { get; } = new FakeTrackerModule();
            public string Wear = "";

            public ConfigNode State
            {
                get
                {
                    var node = new ConfigNode("ScrapYard.InventoryPart");
                    node.AddValue("_name", name);
                    node.AddValue("_id", ID.ToString());
                    node.AddValue("_timesRecovered", TrackerModule.TimesRecovered.ToString());
                    ConfigNode module = node.AddNode("MODULE");
                    module.AddValue("name", "ModuleWear");
                    module.AddValue("wear", Wear);
                    return node;
                }
                set
                {
                    name = value.GetValue("_name");
                    uint id;
                    ID = uint.TryParse(value.GetValue("_id"), out id) ? id : 0;
                    int times;
                    TrackerModule.TimesRecovered = int.TryParse(value.GetValue("_timesRecovered"), out times) ? times : 0;
                    Wear = value.GetNode("MODULE")?.GetValue("wear") ?? "";
                }
            }

            public FakePart() { }

            public FakePart(string name, uint id, int times, string wear = "")
            {
                this.name = name;
                ID = id;
                TrackerModule.TimesRecovered = times;
                Wear = wear;
            }
        }

        public class FakeInventory
        {
            private HashSet<FakePart> internalInventory = new HashSet<FakePart>();
            public bool Enabled = true;
            public bool InventoryEnabled => Enabled;

            public FakePart AddPart(FakePart part)
            {
                internalInventory.Add(part);
                return part;
            }

            public FakePart RemovePart(uint id)
            {
                FakePart found = internalInventory.FirstOrDefault(p => p.ID == id);
                if (found != null) internalInventory.Remove(found);
                return found;
            }

            public string Ids => string.Join(",", internalInventory.Select(p => p.ID).OrderBy(i => i)
                .Select(i => i.ToString()).ToArray());

            public FakePart Get(uint id) => internalInventory.FirstOrDefault(p => p.ID == id);
            public IEnumerable<FakePart> All => internalInventory;
        }

        public class FakeTracker
        {
            public class TrackObject
            {
                public int buildsTotal, buildsNew, buildsInventoried, usesTotal, usesNew, usesInventoried;
            }

            private Dictionary<FakePart, TrackObject> _buildTracker = new Dictionary<FakePart, TrackObject>();
            public bool TrackerEnabled => true;

            public void AddBuild(string name, int uses = 1)
            {
                TrackObject t = Of(name);
                if (t == null) _buildTracker[new FakePart(name, 0, 0)] = t = new TrackObject();
                t.buildsTotal++;
                t.buildsNew++;
                t.usesTotal += uses;
                t.usesNew += uses;
            }

            public TrackObject Of(string name) =>
                _buildTracker.Where(kv => kv.Key.Name == name).Select(kv => kv.Value).FirstOrDefault();

            public string Counts(string name)
            {
                TrackObject t = Of(name);
                return t == null ? "none" : t.buildsNew + "/" + t.usesNew;
            }
        }

        public class FakeScrapYard
        {
            public static FakeScrapYard Instance { get; set; }
            public FakeInventory TheInventory { get; } = new FakeInventory();
            public FakeTracker PartTracker { get; } = new FakeTracker();
        }

        // ---- the test world ----

        private readonly List<string> logLines = new List<string>();
        private readonly ScrapYardPartsAdapter parts;
        private float realtime = 100f;

        public ScrapYardTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateRecorder.ResetForTesting();
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            ModProgressKeeper.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            LedgerHeldWindow.ResetForTesting();
            ScrapYardLive live = Bind();
            parts = new ScrapYardPartsAdapter(() => live);
            ModProgressKeeper.AdaptersForTesting = new IModProgressAdapter[]
                { parts, new ScrapYardBuildsAdapter(() => live) };
            Load(null);
        }

        public void Dispose()
        {
            FakeScrapYard.Instance = null;
            LedgerHeldWindow.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            ModProgressKeeper.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = null;
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = null;
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ScrapYardLive Bind() => ScrapYardLive.Bind(
            typeof(FakeScrapYard), typeof(FakeInventory), typeof(FakePart), typeof(FakeTracker));

        private static FakeInventory Store => FakeScrapYard.Instance.TheInventory;
        private static FakeTracker Counts => FakeScrapYard.Instance.PartTracker;

        private void Poll(double ut)
        {
            realtime += 1f;
            CommittedFutureIndexCache.NowUtProviderForTesting = () => ut;
            ModProgressKeeper.Tick(ut, realtime);
        }

        /// <summary>A copy of the mod's data, as a save holds it.</summary>
        private static FakeScrapYard Save() => Copy(FakeScrapYard.Instance);

        private static FakeScrapYard Copy(FakeScrapYard of)
        {
            var copy = new FakeScrapYard();
            foreach (FakePart p in of.TheInventory.All)
                copy.TheInventory.AddPart(new FakePart { State = p.State });
            foreach (string name in new[] { "engine", "tank" })
            {
                FakeTracker.TrackObject t = of.PartTracker.Of(name);
                for (int i = 0; t != null && i < t.buildsNew; i++)
                    copy.PartTracker.AddBuild(name);
            }
            return copy;
        }

        /// <summary>A load of <paramref name="save"/>: the mod reads it, the keeper starts over.</summary>
        private void Load(FakeScrapYard save)
        {
            FakeScrapYard.Instance = save != null ? Copy(save) : new FakeScrapYard();
            ModProgressKeeper.OnScenarioLoad();
            parts.NoteLoaded(FakeScrapYard.Instance);
        }

        private void Look(double ut, Action act, bool recovery = false)
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => ut;
            ScrapYardCompat.Look("before", false);
            act();
            ScrapYardCompat.Look("after", recovery);
        }

        private void Recover(double ut, params FakePart[] recovered) => Look(ut, () =>
        {
            foreach (FakePart p in recovered) Store.AddPart(p);
        }, recovery: true);

        private void Launch(double ut, uint? used, string built = "engine") => Look(ut, () =>
        {
            if (used.HasValue) Store.RemovePart(used.Value);
            Counts.AddBuild(built);
        });

        private static List<GameAction> Rows(string modId = ScrapYardPartsAdapter.Id) =>
            Ledger.Actions.Where(a => a.Type == GameActionType.ModProgress && a.ModId == modId).ToList();

        // ---- parts ----

        [Fact]
        public void RecoveredPart_ReturnsOnItsDateAfterARewind()
        {
            Poll(10);
            FakeScrapYard early = Save();
            Recover(100, new FakePart("engine", 7, 1, "worn // a bit"));
            Assert.Single(Rows());
            Assert.Equal(100, Rows()[0].UT);

            Load(early);
            Poll(20);
            Assert.Equal("", Store.Ids);
            Poll(99);
            Assert.Equal("", Store.Ids);
            Poll(101);
            Assert.Equal("7", Store.Ids);
            Assert.Equal(1, Store.Get(7).TrackerModule.TimesRecovered);
            Assert.Equal("engine", Store.Get(7).Name);
            Assert.StartsWith("worn", Store.Get(7).Wear);
            Poll(102);
            Assert.Single(Rows());
        }

        [Fact]
        public void StoreTooBigForOneRow_IsFiledInSeveral_AndEveryPartReturns()
        {
            Poll(10);
            FakeScrapYard early = Save();
            string wear = new string('x', ModProgressRows.MaxUnpackedBytes / 8);
            for (uint id = 1; id <= 9; id++)
                Store.AddPart(new FakePart("engine", id, 1, wear));
            for (int i = 0; i < 6; i++)
                Poll(100 + i);
            // Two parts reach the size of a row.
            Assert.Equal(5, Rows().Count);

            Load(early);
            Poll(20);
            Poll(200);
            Assert.Equal("1,2,3,4,5,6,7,8,9", Store.Ids);
        }

        [Fact]
        public void SameCountsAndSameRows_AreAddedUpOnce()
        {
            var adapter = new ScrapYardBuildsAdapter(() => null);
            var known = new ScrapYardBuilds();
            known.Entries["a"] = new ScrapYardBuilds.Entry
                { Id = "a", UT = 1, Counts = new Dictionary<string, int[]> { ["engine"] = new[] { 1, 1, 0, 1, 1, 0 } } };
            var live = new Dictionary<string, int[]> { ["engine"] = new[] { 1, 1, 0, 1, 1, 0 } };
            Assert.Null(adapter.Diff("builds", known, live, false));
            live["engine"][0] = 2;
            Assert.Null(adapter.Diff("builds", known, live, false));
            // A new read or a new row is looked at again.
            var again = new Dictionary<string, int[]>(live);
            Assert.NotNull(adapter.Diff("builds", known, again, false));
            Assert.NotNull(adapter.Diff("builds", known, again, false));
            Assert.NotNull(adapter.Diff("builds", ScrapYardBuilds.Merge(known, null), live, false));
        }

        [Fact]
        public void PartALaterLaunchTakes_IsHeldBackUntilThen_AndReturnsAfterItsNextRecovery()
        {
            Recover(100, new FakePart("engine", 7, 1), new FakePart("tank", 8, 1));
            FakeScrapYard between = Save();
            Launch(200, used: 7);
            Assert.Equal("8", Store.Ids);
            Recover(300, new FakePart("engine", 7, 2));
            Assert.Equal(3, Rows().Count);

            Load(between);
            Assert.Equal("7,8", Store.Ids);
            Poll(150);
            Assert.Equal("8", Store.Ids);
            Assert.Contains(logLines, l => l.Contains("[ScrapYard]") && l.Contains("held back 1 used part(s)"));
            Poll(250);
            Assert.Equal("8", Store.Ids);
            Poll(301);
            Assert.Equal("7,8", Store.Ids);
            Assert.Equal(2, Store.Get(7).TrackerModule.TimesRecovered);
            // Nothing the timeline did is new progress.
            Assert.Equal(3, Rows().Count);

            // A save made while the part was held back holds it no differently.
            Load(between);
            Poll(150);
            FakeScrapYard held = Save();
            Load(held);
            Poll(160);
            Poll(302);
            Assert.Equal("7,8", Store.Ids);
        }

        [Fact]
        public void RewindBeforeTheRecovery_NeverStoresAPartALaterLaunchTook()
        {
            Poll(10);
            FakeScrapYard early = Save();
            Recover(100, new FakePart("engine", 7, 1));
            Launch(200, used: 7);

            Load(early);
            for (double ut = 20; ut <= 260; ut += 30)
            {
                Poll(ut);
                Assert.Equal("", Store.Ids);
            }
            Assert.Equal(2, Rows().Count);
        }

        [Fact]
        public void PartTakenAfterAnEarlierRewind_IsRemovedFromALaterRewindSave()
        {
            Recover(100, new FakePart("engine", 7, 1));
            FakeScrapYard early = Save();
            Poll(150);
            FakeScrapYard later = Save();

            Load(early);
            Launch(110, used: 7);
            Load(later);
            Poll(151);
            Assert.Equal("", Store.Ids);
        }

        [Fact]
        public void PartTakenBetweenTheLoadAndTheFirstLook_IsNotPutBack()
        {
            Recover(100, new FakePart("engine", 7, 1));
            Load(Save());
            Store.RemovePart(7);
            Poll(101);
            Assert.Equal("", Store.Ids);
            Assert.Equal(2, Rows().Count);
            Load(Save());
            Poll(102);
            Assert.Equal("", Store.Ids);
        }

        [Fact]
        public void PartAnotherModPutsBack_StaysAfterALoad()
        {
            Recover(100, new FakePart("engine", 7, 1));
            Store.RemovePart(7);
            Poll(110);
            Store.AddPart(new FakePart("engine", 7, 1));
            Poll(120);
            Assert.Equal(3, Rows().Count);
            Load(Save());
            Poll(121);
            Assert.Equal("7", Store.Ids);
            Assert.Equal(3, Rows().Count);
            Store.RemovePart(7);
            Poll(130);
            Load(Save());
            Poll(131);
            Assert.Equal("", Store.Ids);
        }

        [Fact]
        public void PartsFromBeforeTheTimelineKeptThem_AreFiledAtTheFirstLook()
        {
            var old = new FakeScrapYard();
            old.TheInventory.AddPart(new FakePart("engine", 7, 3));
            Load(old);
            Poll(500);
            GameAction row = Assert.Single(Rows());
            Assert.Null(row.RecordingId);
            Assert.Null(row.ModLabel);
            Assert.Equal(500, row.UT);
        }

        [Fact]
        public void StoreSwitchedOff_IsLeftAlone_AndTheRowsWait()
        {
            Poll(10);
            FakeScrapYard early = Save();
            Recover(100, new FakePart("engine", 7, 1));
            Load(early);
            Store.Enabled = false;
            Poll(150);
            Assert.Equal("", Store.Ids);
            Store.Enabled = true;
            Poll(151);
            Assert.Equal("7", Store.Ids);
        }

        [Fact]
        public void RecoveryOfACommittedFlight_IsThatFlights_AndAReFlyOfItTakesItBack()
        {
            var tree = new RecordingTree { Id = "t", TreeName = "Ship", RootRecordingId = "rec1", ActiveRecordingId = "rec1" };
            var rec = new Recording
            {
                RecordingId = "rec1", TreeId = "t", VesselName = "Ship", VesselPersistentId = 42,
                TerminalStateValue = TerminalState.Landed
            };
            rec.Points.Add(new TrajectoryPoint { ut = 20 });
            rec.Points.Add(new TrajectoryPoint { ut = 90 });
            tree.Recordings["rec1"] = rec;
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddCommittedInternal(rec);
            Poll(10);
            FakeScrapYard early = Save();

            RecoveryDispatchScope.Open(RecoveredVesselIdentity.FromRawName("Ship", null, 42), 42, "test");
            Recover(100, new FakePart("engine", 7, 1));
            RecoveryDispatchScope.Close("test");
            GameAction row = Assert.Single(Rows());
            Assert.Equal("rec1", row.RecordingId);

            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => new HashSet<string> { "rec1" };
            Load(early);
            Poll(101);
            Assert.Equal("", Store.Ids);
        }

        [Fact]
        public void LaunchInsideTheHeldWindow_KeepsTheLaunchsOwnClock()
        {
            Recover(100, new FakePart("engine", 7, 1));
            LedgerHeldWindow.SetForTesting(130);
            Launch(120, used: 7);
            Assert.Equal(120, Rows().Last().UT);
            Assert.Equal(120, Rows(ScrapYardBuildsAdapter.Id).Last().UT);
        }

        [Fact]
        public void PendingFlightsParts_AreNotFiledAgainWithNoFlight()
        {
            Recover(100, new FakePart("engine", 7, 1));
            string payload = Rows()[0].ModPayload;
            FakeScrapYard save = Save();
            Ledger.RemoveWhere(a => a.Type == GameActionType.ModProgress, "test");
            var evt = new GameStateEvent
            {
                ut = 100, eventType = GameStateEventType.ModProgressMade, recordingId = "p1",
                key = "ScrapYard/parts", detail = "payload=" + payload
            };
            GameStateStore.AddEvent(ref evt);
            var tree = new RecordingTree { Id = "p", TreeName = "Ship", RootRecordingId = "p1", ActiveRecordingId = "p1" };
            tree.Recordings["p1"] = new Recording { RecordingId = "p1", TreeId = "p", VesselName = "Ship" };
            PendingTreeSlot.StashPendingTree(tree);

            Load(save);
            Poll(105);
            Assert.Empty(Rows());
            Assert.Equal("7", Store.Ids);
        }

        // ---- build counts ----

        [Fact]
        public void Builds_CountAgainOnTheirDates_OnTopOfNewOnes()
        {
            Counts.AddBuild("engine");
            Counts.AddBuild("engine");
            Poll(10);
            FakeScrapYard early = Save();
            Launch(100, null);
            Launch(200, null, "tank");
            Assert.Equal("3/3", Counts.Counts("engine"));

            Load(early);
            Launch(50, null);
            Assert.Equal("3/3", Counts.Counts("engine"));
            Assert.Equal("none", Counts.Counts("tank"));
            Poll(101);
            Assert.Equal("4/4", Counts.Counts("engine"));
            Poll(201);
            Assert.Equal("1/1", Counts.Counts("tank"));
            Assert.Equal(4, Rows(ScrapYardBuildsAdapter.Id).Count);

            // A load of that world counts nothing twice.
            Load(Save());
            Poll(202);
            Assert.Equal("4/4", Counts.Counts("engine"));
            Assert.Equal(4, Rows(ScrapYardBuildsAdapter.Id).Count);

            // The build made after the first rewind is missing in the older save only until the look.
            Load(early);
            Poll(60);
            Assert.Equal("3/3", Counts.Counts("engine"));
        }

        [Fact]
        public void BuildCount_ReplaysAtLeastBeforeABuildOfTheSameMoment()
        {
            var b = new ScrapYardBuilds();
            b.Entries["b"] = new ScrapYardBuilds.Entry
                { Id = "b", UT = 5, Counts = new Dictionary<string, int[]> { ["x"] = new[] { 1, 1, 0, 1, 1, 0 } } };
            b.Entries["z"] = new ScrapYardBuilds.Entry
                { Id = "z", UT = 5, AtLeast = true, Counts = new Dictionary<string, int[]> { ["x"] = new[] { 4, 4, 0, 4, 4, 0 } } };
            Assert.Equal(5, b.Total()["x"][0]);
        }

        // ---- row text, binding, fence ----

        [Fact]
        public void RowTexts_RoundTrip_AndRefuseDamage()
        {
            var state = new Dictionary<uint, ScrapYardPart>
            {
                [4000000000] = new ScrapYardPart { Times = 2, Node = new FakePart("a", 1, 2, "w").State.ToString() },
                [5] = new ScrapYardPart { Times = 1, Returned = 1, Out = true }
            };
            Dictionary<uint, ScrapYardPart> back;
            string text = ScrapYardParts.Encode(state);
            Assert.True(ModProgressRows.IsSafeText(text));
            Assert.True(ScrapYardParts.TryDecode(text, out back));
            Assert.Equal(0, ScrapYardPart.Compare(state[4000000000], back[4000000000]));
            Assert.Equal(0, ScrapYardPart.Compare(state[5], back[5]));
            Assert.Equal("w", ConfigNode.Parse(back[4000000000].Node).nodes[0].GetNode("MODULE").GetValue("wear"));

            var builds = ScrapYardBuilds.Diff(null,
                new Dictionary<string, int[]> { ["part with space"] = new[] { 1, 2, 3, 4, 5, 6 } }, 12.5, true, "id");
            ScrapYardBuilds read;
            Assert.True(ScrapYardBuilds.TryDecode(builds.Encode(), out read));
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, read.Entries["id"].Counts["part with space"]);
            Assert.True(read.Entries["id"].AtLeast);
            Assert.Equal(12.5, read.Entries["id"].UT);

            Assert.False(ScrapYardParts.TryDecode(builds.Encode(), out back));
            Assert.False(ScrapYardBuilds.TryDecode(text, out read));
            Assert.False(ScrapYardParts.TryDecode("%%%", out back));
        }

        [Fact]
        public void Bind_NamesWhatAnotherShapeLacks()
        {
            Assert.Null(ScrapYardLive.Bind(typeof(FakeScrapYard), typeof(FakeInventory), typeof(string), typeof(FakeTracker)));
            Assert.Contains(logLines, l => l.Contains("[ScrapYard]") && l.Contains("missing:") && l.Contains("InventoryPart.ID"));
        }

        [Theory]
        [InlineData(false, false, false, false, null)]
        [InlineData(false, false, false, true, "programmatic-recovery")]
        [InlineData(false, false, true, false, "rewinding")]
        [InlineData(false, true, false, false, "ghost-map-vessel")]
        [InlineData(true, false, false, true, null)]
        public void Fence_KeepsParseksOwnCleanUpOutOfTheStore(
            bool inert, bool ghost, bool rewinding, bool suppressed, string expected)
        {
            Assert.Equal(expected, ScrapYardCompat.DecideFence(inert, ghost, rewinding, suppressed));
        }
    }
}
