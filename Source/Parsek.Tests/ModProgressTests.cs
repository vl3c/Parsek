using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// MOD-PROGRESS-RETURNS-ON-ITS-DATE: another mod's own progress is written as
    /// <see cref="GameActionType.ModProgress"/> rows and merged back when the clock reaches
    /// them. The mod here is a fake that keeps a set of letters per body.
    /// </summary>
    [Collection("Sequential")]
    public class ModProgressTests : IDisposable
    {
        private sealed class FakeMod : IModProgressAdapter
        {
            internal readonly Dictionary<string, SortedSet<char>> Live = new Dictionary<string, SortedSet<char>>();
            internal bool InScene = true;
            internal int SmallestRow = 1;
            internal ModProgressOwner OwnerAnswer = ModProgressOwner.NoFlight;
            internal string LabelAnswer;
            internal int Merges;
            internal bool Throw;

            internal void Find(string body, string letters)
            {
                if (!Live.ContainsKey(body)) Live[body] = new SortedSet<char>();
                Live[body].UnionWith(letters);
            }

            internal string Has(string body) => Live.ContainsKey(body) ? new string(Live[body].ToArray()) : "";

            public string ModId => "Fake";

            public bool TryReadLive(out Dictionary<string, object> state)
            {
                if (Throw) throw new InvalidOperationException("boom");
                state = Live.ToDictionary(k => k.Key, k => (object)k.Value);
                return InScene;
            }

            public object Diff(string subject, object known, object live, bool everything)
            {
                var d = new SortedSet<char>((SortedSet<char>)live);
                if (known != null) d.ExceptWith((SortedSet<char>)known);
                return d.Count == 0 || (!everything && d.Count < SmallestRow) ? null : d;
            }

            public bool IsCleared(string subject, object known, object live) =>
                !((SortedSet<char>)live).IsSupersetOf((SortedSet<char>)known);

            public object Merge(object a, object b)
            {
                var m = new SortedSet<char>();
                if (a != null) m.UnionWith((SortedSet<char>)a);
                if (b != null) m.UnionWith((SortedSet<char>)b);
                return m;
            }

            public string Encode(object state) => "x" + new string(((SortedSet<char>)state).ToArray());

            public bool TryDecode(string text, out object state)
            {
                state = text.StartsWith("x") ? new SortedSet<char>(text.Substring(1)) : null;
                return state != null;
            }

            public int MergeIntoLive(IDictionary<string, object> states)
            {
                int changed = 0;
                foreach (var kv in states)
                {
                    int before = Has(kv.Key).Length;
                    Find(kv.Key, new string(((SortedSet<char>)kv.Value).ToArray()));
                    if (Has(kv.Key).Length != before) changed++;
                }
                Merges++;
                return changed;
            }

            public ModProgressOwner Owner(string subject, object delta) => OwnerAnswer;
            public string Label(string subject, object delta) => LabelAnswer;
        }

        private readonly List<string> logLines = new List<string>();
        private readonly FakeMod mod = new FakeMod();
        private float realtime = 100f;

        public ModProgressTests()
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
            ModProgressKeeper.AdaptersForTesting = new IModProgressAdapter[] { mod };
        }

        public void Dispose()
        {
            ModProgressKeeper.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = null;
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void Poll(double ut)
        {
            realtime += 1f;
            ModProgressKeeper.Tick(ut, realtime);
        }

        private void Flush(double ut)
        {
            CommittedFutureIndexCache.NowUtProviderForTesting = () => ut;
            ModProgressHooks.RaiseLedgerLeaving("test");
        }

        /// <summary>A load: the mod holds what its save held, the keeper starts over.</summary>
        private void Load(params string[] bodyThenLetters)
        {
            mod.Live.Clear();
            for (int i = 0; i < bodyThenLetters.Length; i += 2)
                mod.Find(bodyThenLetters[i], bodyThenLetters[i + 1]);
            ModProgressKeeper.OnScenarioLoad();
        }

        private static List<GameAction> Rows() =>
            Ledger.Actions.Where(a => a.Type == GameActionType.ModProgress).ToList();

        // ---- the player rule ----

        [Fact]
        public void AfterARewind_EachPartReturnsOnItsDate_NeverEarlier()
        {
            Poll(100);
            mod.Find("Mun", "a");
            Poll(200);
            mod.Find("Mun", "b");
            mod.Find("Duna", "z");
            Poll(300);
            Poll(300); // one poll may run out of its time budget after the first body
            Assert.Equal(new[] { 200.0, 300.0, 300.0 }, Rows().Select(r => r.UT));

            Load();                       // the rewind: back to a save made at 100
            Poll(150);
            Assert.Equal("", mod.Has("Mun"));
            Poll(200);
            Assert.Equal("a", mod.Has("Mun"));
            Poll(299);
            Assert.Equal("a", mod.Has("Mun"));
            Assert.Equal("", mod.Has("Duna"));
            Poll(301);
            Assert.Equal("ab", mod.Has("Mun"));
            Assert.Equal("z", mod.Has("Duna"));
            Assert.Equal(3, Rows().Count); // what the rows gave back is not written again
        }

        [Fact]
        public void EarlierFindAfterARewind_IsKept_AndGetsItsOwnRow()
        {
            Poll(100);
            mod.Find("Mun", "ab");
            Poll(500);
            Load();
            Poll(110);
            mod.Find("Mun", "b");
            Poll(120);
            Assert.Equal("b", mod.Has("Mun"));
            Assert.Equal(new[] { "xab", "xb" }, Rows().Select(r => r.ModPayload));
            Poll(600);
            Assert.Equal("ab", mod.Has("Mun"));
            Assert.Equal(2, Rows().Count);
        }

        [Fact]
        public void ProgressNoRowHolds_IsFiledAtTheLoadsDate()
        {
            Load("Mun", "abc");           // made before this version of Parsek
            Poll(1000);
            GameAction row = Assert.Single(Rows());
            Assert.Equal(1000.0, row.UT);
            Assert.Equal("xabc", row.ModPayload);
        }

        [Fact]
        public void Reset_EndsTheOlderRows_AndNeverEmptiesALiveMap()
        {
            Poll(100);
            mod.Find("Mun", "abc");
            Poll(200);
            mod.Live["Mun"] = new SortedSet<char>("c");  // the player resets part of the map
            Poll(300);
            GameAction reset = Rows().Last();
            Assert.True(reset.ModProgressClear);
            Assert.Equal("xc", reset.ModPayload);
            mod.Find("Mun", "d");
            Poll(400);
            Assert.Equal("xd", Rows().Last().ModPayload);

            Load();                       // a load past the reset: only what came after it
            Poll(450);
            Assert.Equal("cd", mod.Has("Mun"));

            Load();                       // a rewind to before it: the clock crosses the reset
            Poll(250);
            Assert.Equal("abc", mod.Has("Mun"));
            int rows = Rows().Count;
            Poll(350);
            Assert.Equal("abc", mod.Has("Mun"));
            Assert.Equal(rows, Rows().Count);
        }

        // ---- when a row is written ----

        [Fact]
        public void SmallGrowth_WaitsForAFlush()
        {
            mod.SmallestRow = 3;
            Poll(100);
            mod.Find("Mun", "ab");
            Poll(200);
            Assert.Empty(Rows());
            Flush(250);
            Assert.Equal("xab", Assert.Single(Rows()).ModPayload);
            Flush(260);
            Assert.Single(Rows());
            mod.Find("Mun", "cde");
            Poll(300);
            Assert.Equal("xcde", Rows().Last().ModPayload);
        }

        [Fact]
        public void PollInterval_HoldsBackAPoll()
        {
            mod.Find("Mun", "a");
            ModProgressKeeper.Tick(100, 10f);
            mod.Find("Mun", "b");
            ModProgressKeeper.Tick(100, 10.1f);
            Assert.Single(Rows());
            ModProgressKeeper.Tick(100, 10.3f);
            Assert.Equal(2, Rows().Count);
        }

        [Fact]
        public void ModNotInTheScene_NothingIsAppliedOrLost()
        {
            Ledger.AddAction(new GameAction
            {
                UT = 50, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xa"
            });
            mod.InScene = false;
            Poll(100);
            Assert.Equal(0, mod.Merges);
            mod.InScene = true;
            Poll(200);
            Assert.Equal("a", mod.Has("Mun"));
        }

        [Fact]
        public void UntrustedClock_DoesNothing()
        {
            mod.Find("Mun", "a");
            RecordingStore.RewindUTAdjustmentPending = true;
            Poll(100);
            RecordingStore.RewindUTAdjustmentPending = false;
            Poll(0);
            Assert.Empty(Rows());
            Poll(100);
            Assert.Single(Rows());
        }

        [Fact]
        public void ClockGoingBackWithoutALoad_AppliesTheRowsAgainOnTheirDates()
        {
            Poll(100);
            mod.Find("Mun", "a");
            Poll(200);
            mod.Live.Clear();
            Poll(150);
            Assert.Equal("", mod.Has("Mun"));
            Assert.Contains(logLines, l => l.Contains("[ModProgress]") && l.Contains("the clock went back"));
            Poll(250);
            Assert.Equal("a", mod.Has("Mun"));
        }

        [Fact]
        public void AThrowingMod_IsLogged_AndStopsNothing()
        {
            mod.Throw = true;
            Poll(100);
            Flush(100);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("threw InvalidOperationException"));
        }

        [Fact]
        public void UnreadablePayload_IsSkippedAndSaid()
        {
            foreach (string payload in new[] { "broken", "xa" })
                Ledger.AddAction(new GameAction
                {
                    UT = 50, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = payload
                });
            Poll(100);
            Assert.Equal("a", mod.Has("Mun"));
            Assert.Contains(logLines, l => l.Contains("1 of 2 row(s) hold a payload this build cannot read"));
        }

        [Fact]
        public void UnsafeText_IsRefusedOnce()
        {
            mod.LabelAnswer = "Found; it";
            Poll(50);
            mod.Find("Mun", "a");
            Poll(100);
            Poll(200);
            Assert.Empty(Rows());
            Assert.Equal(1, logLines.Count(l => l.Contains("its text would not survive a save")));
        }

        // ---- whose progress it is ----

        [Fact]
        public void NoFlight_WritesAnUntaggedRow_WithNoEvent()
        {
            GameStateRecorder.TagResolverForTesting = () => "rec-1";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
            mod.Find("Mun", "a");
            Poll(100);
            Assert.Null(Assert.Single(Rows()).RecordingId);
            Assert.Empty(GameStateStore.Events);
        }

        [Fact]
        public void LiveFlight_FilesATaggedEvent_ConvertedToTheSameRow()
        {
            GameStateRecorder.TagResolverForTesting = () => "rec-1";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
            mod.OwnerAnswer = ModProgressOwner.LiveFlight;
            mod.LabelAnswer = "Mun found";
            Poll(50);
            mod.Find("Mun", "a");
            Poll(100);
            Assert.Empty(Rows());
            GameStateEvent evt = Assert.Single(GameStateStore.Events);
            Assert.Equal("rec-1", evt.recordingId);
            Assert.True(LedgerOrchestrator.IsIrreversibleLiveGameplayEvent(evt));

            GameAction row = GameStateEventConverter.ConvertEvent(evt, "rec-1");
            Assert.Equal(GameActionType.ModProgress, row.Type);
            Assert.Equal("Fake", row.ModId);
            Assert.Equal("Mun", row.ModSubject);
            Assert.Equal("xa", row.ModPayload);
            Assert.Equal("Mun found", row.ModLabel);
            Assert.Equal("Mun found", GameActionDisplay.GetDescription(row, null));
            Assert.Equal("Mun found", GameStateEventDisplay.GetDisplayDescription(evt));
        }

        [Fact]
        public void FirstLookAfterALoad_BelongsToNoFlight_AndHasNoTimelineText()
        {
            GameStateRecorder.TagResolverForTesting = () => "rec-1";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
            mod.OwnerAnswer = ModProgressOwner.LiveFlight;
            mod.LabelAnswer = "Mun found";
            Load("Mun", "a", "Duna", "z");
            Poll(100);
            Assert.Equal(2, Rows().Count);
            Assert.All(Rows(), r => { Assert.Null(r.RecordingId); Assert.Null(r.ModLabel); });
            Assert.Empty(GameStateStore.Events);
        }

        [Fact]
        public void LiveFlight_WithNoRecorder_WritesTheRowAtOnce()
        {
            mod.OwnerAnswer = ModProgressOwner.LiveFlight;
            Poll(50);
            mod.Find("Mun", "a");
            Poll(100);
            Assert.True(string.IsNullOrEmpty(Assert.Single(Rows()).RecordingId));
        }

        [Fact]
        public void DiscardedReFly_TakesItsUnownedRows()
        {
            Ledger.AddAction(new GameAction
            {
                UT = 50, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xa",
                ModReFlySessionId = "sess_1"
            });
            Ledger.AddAction(new GameAction
            {
                UT = 60, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xb"
            });
            Assert.Equal(1, ModProgressKeeper.DropRowsOfReFlySession("sess_1", "test"));
            Assert.Equal("xb", Assert.Single(Rows()).ModPayload);
            Assert.Equal(0, ModProgressKeeper.DropRowsOfReFlySession(null, "test"));
        }

        [Fact]
        public void AfterAnUndoneReFly_NothingOfItsWorldIsWritten_UntilTheLoad()
        {
            Load("Mun", "a");
            Poll(100);
            mod.SmallestRow = 3;
            int before = Rows().Count;
            // Too little for a row of its own; the retry's own flush must not write it either.
            mod.Find("Mun", "bc");
            Poll(110);
            ModProgressHooks.RaiseReFlyAttemptUndone("sess_1", "retry");
            Flush(111);
            Poll(112);
            Assert.Equal(before, Rows().Count);
            Load("Mun", "a");
            Poll(50);
            mod.Find("Mun", "xyz");
            Poll(60);
            Assert.Equal("xaxyz", Rows().Last().ModPayload);
        }

        [Fact]
        public void WhenNoLoadFollowsTheUndoneReFly_TheMapIsKeptAsItIs()
        {
            Load("Mun", "a");
            Poll(100);
            ModProgressHooks.RaiseReFlyAttemptUndone("sess_1", "discard");
            mod.Find("Mun", "b");
            for (int i = 1; i < ModProgressKeeper.PollsHeldAfterUndo; i++) Poll(100 + i);
            Assert.DoesNotContain(Rows(), r => r.ModPayload.Contains("b"));
            Poll(130);
            GameAction row = Rows().Last();
            Assert.Equal("xb", row.ModPayload);
            Assert.Equal(130, row.UT);
        }

        [Fact]
        public void ARowCrossed_AsksForNoRecalculation()
        {
            Ledger.AddAction(new GameAction
            {
                UT = 150, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xa"
            });
            Assert.False(LedgerOrchestrator.TryGetNextActionUTAfter(100, out _));
            Ledger.AddAction(new GameAction { UT = 300, Type = GameActionType.FundsEarning, FundsAwarded = 1f });
            Assert.True(LedgerOrchestrator.TryGetNextActionUTAfter(100, out double next));
            Assert.Equal(300, next);
            Assert.Null(LedgerOrchestrator.WhyCrossingRecalculates(Ledger.Actions, 100, 200, r => 0, r => true));
        }

        [Fact]
        public void SuppressedFlightsRow_IsLeftOut()
        {
            var rows = new[]
            {
                new GameAction { UT = 10, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xa", RecordingId = "old" },
                new GameAction { UT = 10, Type = GameActionType.ModProgress, ModId = "Fake", ModSubject = "Mun", ModPayload = "xb" },
                new GameAction { UT = 10, Type = GameActionType.ModProgress, ModId = "Other", ModSubject = "Mun", ModPayload = "xc" },
            };
            var got = ModProgressRows.CollectRows(rows, "Fake", double.NegativeInfinity, 20, new HashSet<string> { "old" });
            Assert.Equal("xb", Assert.Single(got).ModPayload);
        }

        // ---- text and the row itself ----

        [Theory]
        [InlineData("Mun", true)]
        [InlineData("a/b", true)]
        [InlineData("a//b", false)]
        [InlineData("a;b", false)]
        [InlineData("a{b", false)]
        [InlineData(" a", false)]
        [InlineData("a\nb", false)]
        [InlineData("", false)]
        public void SafeText(string text, bool safe) => Assert.Equal(safe, ModProgressRows.IsSafeText(text));

        [Fact]
        public void PackedBytes_RoundTripThroughASavedRow()
        {
            var rng = new Random(7);
            foreach (int size in new[] { 1, 2, 3, 1000, 70000 })
            {
                var bytes = new byte[size];
                rng.NextBytes(bytes);
                string packed = ModProgressRows.PackBytes(bytes);
                Assert.True(ModProgressRows.IsSafeText(packed));
                Assert.DoesNotContain("=", packed);

                var node = new ConfigNode("LEDGER");
                new GameAction
                {
                    UT = 1, Type = GameActionType.ModProgress, ModId = "m", ModSubject = "s", ModPayload = packed
                }.SerializeInto(node);
                byte[] back;
                Assert.True(ModProgressRows.TryUnpackBytes(
                    GameAction.DeserializeFrom(node.GetNode("GAME_ACTION")).ModPayload, out back));
                Assert.Equal(bytes, back);
            }
            byte[] none;
            Assert.False(ModProgressRows.TryUnpackBytes("%%%", out none));
        }

        [Fact]
        public void Event_NamingNothing_MakesNoRow()
        {
            foreach (string key in new[] { null, "", "Fake", "/Mun", "Fake/" })
                Assert.Null(GameStateEventConverter.ConvertEvent(new GameStateEvent
                {
                    ut = 1, eventType = GameStateEventType.ModProgressMade, key = key, detail = "payload=xa"
                }, null));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("names no mod, no subject or no payload"));
        }

        [Fact]
        public void Row_MovesNoPool_AndNeedsNoTimelineWarning()
        {
            Assert.False(LedgerOrchestrator.IsResourceImpactingAction(GameActionType.ModProgress));
            Assert.False(RecalculationEngine.IsEarningType(GameActionType.ModProgress));
            Assert.False(RecalculationEngine.IsSpendingType(GameActionType.ModProgress));
            TimelineEntryDisplay.MapGameActionType(GameActionType.ModProgress);
            Assert.DoesNotContain(logLines, l => l.Contains("Unknown GameActionType"));
        }
    }
}
