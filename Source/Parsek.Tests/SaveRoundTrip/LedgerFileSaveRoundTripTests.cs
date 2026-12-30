using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the ledger's own save node (its rows, the pre-ledger
    /// progress seed and the stock-shadow take-back carried beside them) and of the kerbal
    /// slots the scenario node carries. Row contents are covered field by field by
    /// <see cref="GameActionSaveRoundTripTests"/>; here a row compares by its saved form, and
    /// every OTHER static field of <see cref="Ledger"/> must survive or be classified.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(Ledger))]
    [SaveRoundTripCovers(typeof(PreLedgerProgressSeed))]
    [SaveRoundTripCovers(typeof(PreLedgerContractAdoption))]
    [SaveRoundTripCovers(typeof(PreLedgerSubjectSeed))]
    [SaveRoundTripCovers(typeof(KerbalsModule))]
    [SaveRoundTripCovers(typeof(GapTakeoverRecord))]
    public class LedgerFileSaveRoundTripTests : IDisposable
    {
        public LedgerFileSaveRoundTripTests()
        {
            ParsekLog.SuppressLogging = true;
            Ledger.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
        }

        public void Dispose()
        {
            Ledger.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static string SavedForm(object row)
        {
            var parent = new ConfigNode("P");
            ((GameAction)row).SerializeInto(parent);
            return parent.ToString();
        }

        private static string CompareRows(object written, object read)
        {
            var a = ((System.Collections.IEnumerable)written).Cast<object>().Select(SavedForm).ToList();
            var b = ((System.Collections.IEnumerable)read).Cast<object>().Select(SavedForm).ToList();
            if (a.Count != b.Count) return "wrote " + a.Count + " rows, read " + b.Count;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return "row " + i + " saved form differs after load";
            return null;
        }

        /// <summary>Two well-formed rows: the row codec writes a per-type subset, so a fully filled row would not compare.</summary>
        private static List<GameAction> Rows() => new List<GameAction>
        {
            new GameAction { UT = 10.5, Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5.25f, Sequence = 1 },
            new GameAction { UT = 20.25, Type = GameActionType.FundsEarning, FundsAwarded = 1234.5f,
                FundsSource = FundsEarningSource.ContractComplete, RecordingId = "rec-a", Sequence = 2 },
        };

        internal static FieldSpec LedgerSpec() => new FieldSpec(typeof(Ledger))
            .Derived("moves on every ledger change, including the load itself", "StateVersion")
            .Fill("actions", () => Rows())
            .Compare("actions", CompareRows)
            .Fill("unreadableActionNodes", () => UnreadableRows())
            .Compare("unreadableActionNodes", CompareNodes)
            .Derived("held only when a newer build wrote the ledger (SaveFormatHoldTests); a filled hold "
                + "would replace the rows this round-trip writes", "heldUnreadableLedgerNode")
            .Fill("heldUnreadableLedgerNode", () => null)
            .Fill("gapTakeovers", () => GapTakeovers())
            .Compare("gapTakeovers", CompareGapTakeovers);

        /// <summary>Two uninstall gap takeovers: an older complete one and an open one with
        /// some categories captured (counts included) and two kerbals dead in its gap.</summary>
        private static List<GapTakeoverRecord> GapTakeovers()
        {
            var done = new GapTakeoverRecord("gap_done", 7200.5, 3600.25);
            done.CloseRemaining();
            var open = new GapTakeoverRecord("gap_open", 90000.125, 45000.75);
            open.MarkCaptured(GapTakeoverRecord.Contracts, 3);
            open.MarkCaptured(GapTakeoverRecord.FundsPool, 1);
            open.MarkCaptured(GapTakeoverRecord.Tech, 0);
            open.AddDeadInGap("Bill Kerman");
            open.AddDeadInGap("Val Kerman");
            return new List<GapTakeoverRecord> { done, open };
        }

        private static string GapSavedForm(GapTakeoverRecord record)
        {
            var parent = new ConfigNode("P");
            record.SerializeInto(parent);
            return parent.ToString();
        }

        private static string CompareGapTakeovers(object written, object read)
        {
            var a = ((System.Collections.IEnumerable)written).Cast<GapTakeoverRecord>().ToList();
            var b = ((System.Collections.IEnumerable)read).Cast<GapTakeoverRecord>().ToList();
            if (a.Count != b.Count) return "wrote " + a.Count + " gap takeovers, read " + b.Count;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Id != b[i].Id || a[i].ResumeUT != b[i].ResumeUT
                    || a[i].LastParsekSaveUT != b[i].LastParsekSaveUT)
                    return "gap takeover " + i + " id / UTs differ after load";
                foreach (string c in GapTakeoverRecord.AllCategories)
                    if (a[i].IsCategoryCaptured(c) != b[i].IsCategoryCaptured(c)
                        || a[i].CategoryCount(c) != b[i].CategoryCount(c))
                        return "gap takeover " + i + " category " + c + " differs after load";
                if (!a[i].DeadInGap.SequenceEqual(b[i].DeadInGap))
                    return "gap takeover " + i + " dead-in-gap kerbals differ after load";
                if (GapSavedForm(a[i]) != GapSavedForm(b[i]))
                    return "gap takeover " + i + " saved form differs after load";
            }
            return null;
        }

        /// <summary>A row a newer build wrote (an id this build does not define), kept verbatim.</summary>
        private static List<ConfigNode> UnreadableRows()
        {
            var node = new ConfigNode("GAME_ACTION");
            node.AddValue("ut", "30.5");
            node.AddValue("type", "9999");
            node.AddValue("futureKey", "kept as written");
            node.AddNode("FUTURE_CHILD").AddValue("x", "1");
            return new List<ConfigNode> { node };
        }

        private static string CompareNodes(object written, object read)
        {
            var a = ((System.Collections.IEnumerable)written).Cast<ConfigNode>().Select(n => n.ToString()).ToList();
            var b = ((System.Collections.IEnumerable)read).Cast<ConfigNode>().Select(n => n.ToString()).ToList();
            if (a.Count != b.Count) return "wrote " + a.Count + " unreadable rows, read " + b.Count;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return "unreadable row " + i + " differs after load";
            return null;
        }

        [Fact]
        public void LedgerNode_RoundTripsEveryStaticField()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                FieldSpec spec = LedgerSpec();
                var rt = new FieldRoundTrip(new[] { spec });
                StaticRoundTrip.Fill(typeof(Ledger), rt, spec);
                Dictionary<string, object> written = StaticRoundTrip.Capture(typeof(Ledger));

                ConfigNode saved = Ledger.BuildSaveNode();
                Ledger.ResetForTesting();
                Assert.True(Ledger.LoadFromNode(saved), "ledger did not load its own save node");

                List<string> problems = StaticRoundTrip.Diff(typeof(Ledger), written, rt, spec);
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("Ledger", problems));
            });
        }

        [Fact]
        public void GapTakeoverRecord_FieldSetIsTheOneTheSaveWrites()
        {
            // SerializeInto writes the id, both UTs, each category's captured flag and count and
            // the kerbals dead in the gap (the round-trip cell above covers each).
            // A new field reds here so it is either saved or classified, not silently dropped.
            var fields = FieldRoundTrip.GetFields(typeof(GapTakeoverRecord)).Select(FieldRoundTrip.LogicalName);
            Assert.Equal(new[] { "Id", "LastParsekSaveUT", "ResumeUT", "captured", "counts", "deadInGap" },
                fields.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        private static readonly FieldInfo SlotsField =
            typeof(KerbalsModule).GetField("slots", BindingFlags.Instance | BindingFlags.NonPublic);

        [Fact]
        public void KerbalSlots_RoundTripEveryField()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(new[]
                {
                    new FieldSpec(typeof(KerbalsModule.KerbalSlot)).NotPersisted(
                        "derived: every crew walk clears and sets it from the rows and the clock",
                        "OwnerNotOnCrewYet", "PendingMark", "CoverPath", "CoverActiveIndex"),
                });
                var slots = new Dictionary<string, KerbalsModule.KerbalSlot>();
                for (int i = 0; i < 2; i++)
                {
                    var slot = rt.Build<KerbalsModule.KerbalSlot>();
                    slots[slot.OwnerName] = slot; // the save keys a slot by its owner
                    // and writes a mark with the chain name it belongs to
                    slot.Marks = slot.Marks.Values.Select((mark, at) => new { mark, name = slot.Chain[at] })
                        .ToDictionary(e => e.name, e => e.mark, StringComparer.Ordinal);
                }

                var module = new KerbalsModule();
                SlotsField.SetValue(module, slots);
                var node = new ConfigNode("PARSEK");
                module.SaveSlots(node);

                var reloaded = new KerbalsModule();
                reloaded.LoadSlots(node);

                List<string> problems = rt.Diff(slots, SlotsField.GetValue(reloaded), "KerbalsModule.slots");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("KerbalsModule slots", problems));
            });
        }

        [Fact]
        public void KerbalSlot_FieldSetIsTheOneTheSaveWrites()
        {
            // SaveSlots writes owner, trait, permanentlyGone and the chain with its marks;
            // OwnerNotOnCrewYet and the Cover fields are derived by every crew walk, and an entry
            // with no name yet (PendingMark) is not saved. A new KerbalSlot field reds here so it is
            // either saved or classified, not silently dropped on load.
            var fields = FieldRoundTrip.GetFields(typeof(KerbalsModule.KerbalSlot)).Select(FieldRoundTrip.LogicalName);
            Assert.Equal(new[] { "Chain", "CoverActiveIndex", "CoverPath", "Marks", "OwnerName",
                    "OwnerNotOnCrewYet", "OwnerPermanentlyGone", "OwnerTrait", "PendingMark" },
                fields.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }
    }
}
