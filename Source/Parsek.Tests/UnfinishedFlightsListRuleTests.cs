using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Rewind design 1.9 (owner ruling 2026-12-29): the Unfinished Flights list holds only
    /// ships that crashed, are falling, or whose landing is only predicted, while the slot of
    /// every ship left in orbit or on an escape path stays open: its rewind point is kept and
    /// its own row carries Fly and Seal.
    /// </summary>
    [Collection("Sequential")]
    public class UnfinishedFlightsListRuleTests : IDisposable
    {
        private const string TreeId = "tree_1";
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress = ParsekLog.SuppressLogging;
        private readonly bool priorStoreSuppress = RecordingStore.SuppressLogging;
        private readonly RecordingTree tree;
        private readonly List<RewindPoint> points = new List<RewindPoint>();
        private readonly List<RecordingSupersedeRelation> supersedes = new List<RecordingSupersedeRelation>();

        public UnfinishedFlightsListRuleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            tree = new RecordingTree { Id = TreeId, TreeName = "Carrier", RootRecordingId = "carrier" };
            RecordingStore.AddCommittedTreeForTesting(tree);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        // --- The three situations of the ruling ---------------------------------

        // Four probes let go by one staging, two crash.
        // catches: the safe probes listed (the old rule), or their slots closed with the list.
        [Fact]
        public void FourProbesByOneStaging_ListsTheTwoThatCrash_AllFourStayOpen()
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Add("p1", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Add("p2", TerminalState.Destroyed, "bp_1", null, 100, 300);
            Add("p3", TerminalState.SubOrbital, "bp_1", null, 100, 400);
            Add("p4", TerminalState.Orbiting, "bp_1", null, 100, 400);
            RewindPoint rp = Point("rp_1", "bp_1", 100, "carrier_after", "p1", "p2", "p3", "p4");
            Install();

            Assert.Equal(new[] { "p2", "p3" }, Listed());
            foreach (string id in new[] { "p1", "p2", "p3", "p4" })
                Assert.True(EffectiveState.IsUnfinishedFlight(Get(id)), id + " must stay open");
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding, Action("p1"));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal, Action("p2"));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal, Action("p3"));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding, Action("p4"));
            Assert.False(RewindPointReaper.IsReapEligible(rp, supersedes));
            Assert.Contains(logLines, l => l.Contains(
                "[UnfinishedFlights] UnfinishedFlightListed=false rec=p1 reason=safe terminal=Orbiting ending=p1 rp=rp_1 slot=1"));
            Assert.Contains(logLines, l => l.Contains(
                "[UnfinishedFlights] UnfinishedFlightListed=true rec=p3 reason=falling"));
        }

        // Four probes let go by four undocks, two crash.
        [Fact]
        public void FourProbesByFourUndocks_ListsTheTwoThatCrash_EveryPointIsKept()
        {
            string bp = null;
            for (int i = 1; i <= 4; i++)
            {
                string next = "bp_" + i;
                Add(i == 1 ? "carrier" : "carrier_" + i, null, bp, next, 100 * (i - 1), 100 * i);
                bp = next;
            }
            Add("carrier_5", TerminalState.Orbiting, "bp_4", null, 400, 900);
            for (int i = 1; i <= 4; i++)
            {
                Add("p" + i, i % 2 == 0 ? TerminalState.Destroyed : TerminalState.Orbiting,
                    "bp_" + i, null, 100 * i, 900);
                Point("rp_" + i, "bp_" + i, 100 * i, "carrier_" + (i + 1), "p" + i);
            }
            Install();

            Assert.Equal(new[] { "p2", "p4" }, Listed());
            foreach (RewindPoint rp in points)
                Assert.False(RewindPointReaper.IsReapEligible(rp, supersedes), rp.RewindPointId);
            for (int i = 1; i <= 4; i++)
                Assert.NotEqual(RecordingsTableUI.ReFlyColumnAction.None, Action("p" + i));
        }

        // A tanker fills a station and undocks; the player stays with either half.
        [Theory]
        [InlineData("station", "tanker")]
        [InlineData("tanker", "station")]
        public void TankerVisit_WhicheverHalfThePlayerStaysWith_NothingIsListed(string flown, string other)
        {
            Add("docked", null, null, "bp_1", 0, 100);
            Add(flown, TerminalState.Orbiting, "bp_1", null, 100, 400);
            Add(other, TerminalState.Orbiting, "bp_1", null, 100, 400);
            RewindPoint rp = Point("rp_1", "bp_1", 100, flown, other);
            Install();

            Assert.Empty(Listed());
            Assert.True(EffectiveState.IsUnfinishedFlight(Get(other)));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding, Action(other));
            Assert.False(RewindPointReaper.IsReapEligible(rp, supersedes));
        }

        // An escape path is stored as SubOrbital, so even the ship the player flew was listed as
        // falling. catches: the escape read as a fall, on the flown half and on the other one.
        [Fact]
        public void EscapePath_IsNotListed_AndItsFlightStaysOpen()
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Escaping(Add("flown", TerminalState.SubOrbital, "bp_1", null, 100, 400));
            Escaping(Add("stage", TerminalState.SubOrbital, "bp_1", null, 100, 400));
            RewindPoint rp = Point("rp_1", "bp_1", 100, "flown", "stage");
            Install();

            Assert.Empty(Listed());
            foreach (string id in new[] { "flown", "stage" })
            {
                Assert.True(EffectiveState.IsUnfinishedFlight(Get(id)));
                Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding, Action(id));
                Assert.Contains(logLines, l => l.Contains("UnfinishedFlightListed=false rec=" + id + " reason=escaping"));
            }
            Assert.False(RewindPointReaper.IsReapEligible(rp, supersedes));
            Assert.Equal(TerminalState.SubOrbital, RewindInvoker.ResolveSlotSafeEnding(rp.ChildSlots[1]));
        }

        // --- What the ending is read from ---------------------------------------

        // A probe left in orbit, flown on later and lost: its flight is still open, so it is
        // listed from then on (player rule 5).
        [Theory]
        [InlineData(TerminalState.Orbiting, false)]
        [InlineData(TerminalState.Destroyed, true)]
        public void SafeShipFlownOn_IsListedOnlyOnceItCrashes(TerminalState laterEnding, bool listed)
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Add("p1", TerminalState.Orbiting, "bp_1", "bp_switch", 100, 400);
            Add("p1_on", laterEnding, "bp_switch", null, 500, 700);
            tree.BranchPoints.Single(b => b.Id == "bp_switch").Type = BranchPointType.VesselSwitchContinuation;
            Point("rp_1", "bp_1", 100, "carrier_after", "p1");
            Install();

            Assert.True(EffectiveState.IsUnfinishedFlight(Get("p1")));
            Assert.Equal(listed ? new[] { "p1" } : new string[0], Listed());
        }

        // A probe that reached orbit was flown again from its separation and lost: the merge
        // replaced the second half of its recording, and the row that stays stands for the crash.
        // catches: the listing read from the replaced ending.
        [Theory]
        [InlineData(TerminalState.Destroyed, true)]
        [InlineData(TerminalState.Orbiting, false)]
        public void ReFlownShip_IsJudgedByTheReFlight(TerminalState reFlownEnding, bool listed)
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording head = Add("p1", null, "bp_1", null, 100, 100.5);
            Recording tip = Add("p1_tip", listed ? TerminalState.Orbiting : TerminalState.Destroyed, null, null, 100.5, 400);
            head.ChainId = tip.ChainId = "chain_p1";
            head.ChainIndex = 0;
            tip.ChainIndex = 1;
            Add("p1_again", reFlownEnding, "bp_1", null, 100.5, 300);
            supersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr_1",
                OldRecordingId = "p1_tip",
                NewRecordingId = "p1_again",
            });
            Point("rp_1", "bp_1", 100, "carrier_after", "p1");
            Install();

            string[] open = EffectiveState.ComputeERS().Where(r => EffectiveState.IsUnfinishedFlight(r))
                .Select(r => r.RecordingId).ToArray();
            Assert.Single(open);
            Assert.Equal(listed ? open : new string[0], Listed());
        }

        // A slot an older version stashed stays listed, whatever its ending.
        [Fact]
        public void StashedSafeShip_StaysListed()
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Add("p1", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Point("rp_1", "bp_1", 100, "carrier_after", "p1").ChildSlots[1].Stashed = true;
            Install();

            Assert.Equal(new[] { "p1" }, Listed());
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal, Action("p1"));
        }

        [Theory]
        [InlineData(null, false, false, true, "endingUnknown")]
        [InlineData(TerminalState.Destroyed, false, false, true, "crashed")]
        [InlineData(TerminalState.SubOrbital, false, false, true, "falling")]
        [InlineData(TerminalState.SubOrbital, true, false, false, "escaping")]
        [InlineData(TerminalState.Orbiting, false, false, false, "safe")]
        [InlineData(TerminalState.Landed, false, false, false, "safe")]
        [InlineData(TerminalState.Orbiting, false, true, true, "stashed")]
        public void EndingNeedsAttention_Cases(
            TerminalState? terminal, bool escaping, bool stashed, bool listed, string reason)
        {
            var rec = new Recording { RecordingId = "r", TerminalStateValue = terminal, ExplicitEndUT = 400 };
            if (escaping) Escaping(rec);
            Assert.Equal(listed, UnfinishedFlightClassifier.EndingNeedsAttention(rec, stashed, out string actual));
            Assert.Equal(reason, actual);
        }

        // --- What reads the list ------------------------------------------------

        // catches: a safe ship that cannot be archived, or a listed one that can.
        [Fact]
        public void Archive_AllowsTheSafeShip_RefusesTheListedOne()
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording safe = Add("safe", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording lost = Add("lost", TerminalState.Destroyed, "bp_1", null, 100, 300);
            Point("rp_1", "bp_1", 100, "carrier_after", "safe", "lost");
            Install();
            RecordingsTableUI table = RecordingsTableClickHandlerCharacterizationTests.MakeTable();

            table.ApplyRecordingArchiveToggle(safe, true);
            table.ApplyRecordingArchiveToggle(lost, true);

            Assert.True(safe.Hidden);
            Assert.False(lost.Hidden);
            Assert.True(EffectiveState.IsUnfinishedFlight(safe), "archiving a ship must not close its flight");
        }

        // A ship archived while it was safe, then flown on and lost, is listed from then on.
        // catches: a folder that counts a row it does not draw, and a Timeline without the crash.
        [Theory]
        [InlineData(TerminalState.Orbiting, false)]
        [InlineData(TerminalState.Destroyed, true)]
        public void ArchivedShip_IsShownOnceItIsListed(TerminalState laterEnding, bool shown)
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording ship = Add("p1", TerminalState.Orbiting, "bp_1", "bp_switch", 100, 400);
            Add("p1_on", laterEnding, "bp_switch", null, 500, 700);
            tree.BranchPoints.Single(b => b.Id == "bp_switch").Type = BranchPointType.VesselSwitchContinuation;
            Point("rp_1", "bp_1", 100, "carrier_after", "p1");
            ship.Hidden = true;
            Install();
            GroupHierarchyStore.HideActive = true;

            Assert.Equal(shown ? new[] { "p1" } : new string[0], Listed());
            Assert.False(RecordingsTableUI.ShouldSkipRecordingRow(ship, null, inUnfinishedFlights: true));
            Assert.True(RecordingsTableUI.ShouldSkipRecordingRow(ship, null), "its own row stays archived");
            TimelineEntryType[] rows = TimelineBuilder.Build(
                    RecordingStore.CommittedRecordings, new List<GameAction>(), new List<Milestone>(), _ => true)
                .Where(e => e.RecordingId == "p1").Select(e => e.Type).ToArray();
            Assert.Equal(shown
                ? new[] { TimelineEntryType.UnfinishedFlightSeparation }
                : new TimelineEntryType[0], rows);
        }

        // The Rewind button gives way only on a listed row. catches: a ship on an escape path,
        // the launched one included, that lost its Rewind button to a list it is not on.
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void RewindButton_GivesWayOnlyOnAListedRow(bool escaping, bool shown)
        {
            Recording ship = Add("ship", TerminalState.SubOrbital, null, "bp_1", 0, 400);
            ship.RewindSaveFileName = "parsek_rw_ship";
            if (escaping) Escaping(ship);
            Add("p1", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Point("rp_1", "bp_1", 100, "ship", "p1");
            Install();

            Assert.True(EffectiveState.IsUnfinishedFlight(ship));
            Assert.Equal(shown, RecordingsTableUI.ShouldShowLegacyRewindButton(ship, 1000));
        }

        // The Timeline calls only a listed ship an Unfinished Flight. The safe ones keep Fly and
        // Seal on a plain Separation row, at the separation, in the Re-Fly view too.
        [Fact]
        public void Timeline_SafeShipIsAPlainSeparationThatStillOffersFly()
        {
            Add("carrier", null, null, "bp_1", 0, 100);
            Add("carrier_after", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording safe = Add("safe", TerminalState.Orbiting, "bp_1", null, 100, 400);
            Recording lost = Add("lost", TerminalState.Destroyed, "bp_1", null, 100, 300);
            RewindPoint rp = Point("rp_1", "bp_1", 100, "carrier_after", "safe", "lost");
            Install();

            List<TimelineEntry> rows = TimelineBuilder.Build(
                RecordingStore.CommittedRecordings, new List<GameAction>(), new List<Milestone>(), _ => true);
            TimelineEntry RowOf(string id) => rows.Single(e => e.RecordingId == id
                && (e.Type == TimelineEntryType.Separation || e.Type == TimelineEntryType.UnfinishedFlightSeparation));

            TimelineEntry safeRow = RowOf("safe"), lostRow = RowOf("lost");
            Assert.Equal(TimelineEntryType.Separation, safeRow.Type);
            Assert.Equal(SignificanceTier.T2, safeRow.Tier);
            Assert.True(safeRow.OffersReFly);
            Assert.Equal(100, safeRow.UT);
            Assert.DoesNotContain("Unfinished", safeRow.DisplayText);
            Assert.Equal(TimelineEntryType.UnfinishedFlightSeparation, lostRow.Type);
            Assert.True(lostRow.OffersReFly);
            Assert.True(TimelineWindowUI.HasActionableFlyOrSealButton(
                safeRow, safe, RecordingsTableUI.UnfinishedFlightRewindRoute.Resolved, rp, 1));
            Assert.False(TimelineWindowUI.IsReFlyRow(new TimelineEntry { Type = TimelineEntryType.Separation }));

            // Sealed: the row stays, the buttons go.
            safe.MergeState = MergeState.Immutable;
            Install();
            rows = TimelineBuilder.Build(
                RecordingStore.CommittedRecordings, new List<GameAction>(), new List<Milestone>(), _ => true);
            Assert.False(RowOf("safe").OffersReFly);
        }

        // --- Helpers ------------------------------------------------------------

        private Recording Add(string id, TerminalState? ending, string parentBp, string childBp, double start, double end)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                MergeState = MergeState.CommittedProvisional,
                TerminalStateValue = ending,
                ParentBranchPointId = parentBp,
                ChildBranchPointId = childBp,
                TreeId = TreeId,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
            };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Link(parentBp, id, start, parent: false);
            Link(childBp, id, end, parent: true);
            return rec;
        }

        private void Link(string bpId, string recId, double ut, bool parent)
        {
            if (bpId == null) return;
            BranchPoint bp = tree.BranchPoints.FirstOrDefault(b => b.Id == bpId);
            if (bp == null)
            {
                bp = new BranchPoint
                {
                    Id = bpId,
                    UT = ut,
                    Type = BranchPointType.Undock,
                    ParentRecordingIds = new List<string>(),
                    ChildRecordingIds = new List<string>(),
                };
                tree.BranchPoints.Add(bp);
            }
            (parent ? bp.ParentRecordingIds : bp.ChildRecordingIds).Add(recId);
        }

        /// <summary>The first slot is the ship the player stayed with.</summary>
        private RewindPoint Point(string id, string bpId, double ut, params string[] slotIds)
        {
            var rp = new RewindPoint
            {
                RewindPointId = id,
                BranchPointId = bpId,
                UT = ut,
                SessionProvisional = false,
                FocusSlotIndex = 0,
                ChildSlots = slotIds.Select((r, i) => new ChildSlot
                {
                    SlotIndex = i,
                    OriginChildRecordingId = r,
                    Controllable = true,
                }).ToList(),
            };
            points.Add(rp);
            return rp;
        }

        /// <summary>On its way out of Kerbin's pull, periapsis clear of the air.</summary>
        private static void Escaping(Recording rec)
        {
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitSemiMajorAxis = -3000000;
            rec.TerminalOrbitEccentricity = 1.25;
            rec.TerminalOrbitEpoch = 100;
        }

        private void Install()
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = supersedes,
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = points,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording Get(string id) => EffectiveState.FindCommittedRecordingByIdRaw(id);

        private static string[] Listed()
            => UnfinishedFlightsGroup.ComputeMembers().Select(r => r.RecordingId).OrderBy(x => x).ToArray();

        private static RecordingsTableUI.ReFlyColumnAction Action(string id)
            => RecordingsTableUI.ResolveReFlyColumnAction(Get(id));
    }
}
