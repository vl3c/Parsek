using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Ruling R10 (design-recorder-format-step.md 8.6.3, 8.6.4): a Re-Fly point whose slots name
    /// a layout-1 recording (below the first layout older builds hold inert) is stored plain, so
    /// an older build keeps it open; every other point is stored compressed. The pure rule, its wiring into the writer, the slot
    /// builder that feeds it the layouts, and the 8.6.4 replay (an older build reading the
    /// plain point concludes nothing).
    /// </summary>
    [Collection("Sequential")]
    public class RewindPointPlainRuleTests : IDisposable
    {
        // Real layouts, never derived from Current: the rule compares against the fixed
        // first layout older builds hold inert (2), so layout 1 is the old one at every Current.
        private const int Layout1 = 1;
        private const int Layout2 = 2;

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindPointPlainRuleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindPointReaper.ResetTestOverrides();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-rp-plain-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            RewindFileContainer.AfterCompressedWriteForTesting = null;
            RewindPointReaper.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            catch { }
        }

        private static RewindPoint Rp(params string[] slotRecordingIds)
        {
            var rp = new RewindPoint
            {
                RewindPointId = "rp_r10",
                BranchPointId = "bp_r10",
                SessionProvisional = false,
                ChildSlots = new List<ChildSlot>(),
            };
            for (int i = 0; i < slotRecordingIds.Length; i++)
                rp.ChildSlots.Add(new ChildSlot { SlotIndex = i, OriginChildRecordingId = slotRecordingIds[i], Controllable = true });
            return rp;
        }

        private static bool PlainOf(IList<string> slotRecordingIds, Func<string, int?> slotLayoutOf)
            => RewindPointPlainRule.MustWritePlain(slotRecordingIds, slotLayoutOf, out _, out _, out _);

        private static Func<string, int?> Layouts(Dictionary<string, int> map)
            => id => id != null && map.TryGetValue(id, out int v) ? (int?)v : null;

        // ------------------------------------------------------------- the pure rule

        // catches: a point whose slots all name layout-2 recordings kept plain (no space saved).
        [Fact]
        public void AllSlotsLayout2_Compressed()
        {
            var layouts = Layouts(new Dictionary<string, int> { { "a", Layout2 }, { "b", Layout2 }, { "c", Layout2 } });
            Assert.False(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(Rp("a", "b", "c")), layouts,
                out string reason, out int slot, out string rec));
            Assert.Null(reason);
            Assert.Equal(-1, slot);
            Assert.Null(rec);
        }

        // catches: the rule reading only the first slot, only the last, or skipping a disabled one
        // (an older build re-flies a disabled slot's point the moment the slot is re-enabled).
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(1, true)]
        public void OneOldLayoutSlot_AnywhereInTheList_KeepsThePointPlain(int oldIndex, bool disabled)
        {
            var ids = new[] { "a", "b", "c" };
            var map = new Dictionary<string, int> { { "a", Layout2 }, { "b", Layout2 }, { "c", Layout2 } };
            map[ids[oldIndex]] = Layout1;
            var rp = Rp(ids);
            rp.ChildSlots[oldIndex].Disabled = disabled;

            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(rp), Layouts(map),
                out string reason, out int slot, out string rec));
            Assert.Equal(RewindPointPlainRule.ReasonOldLayoutSlot, reason);
            Assert.Equal(oldIndex, slot);
            Assert.Equal(ids[oldIndex], rec);
        }

        // catches: an unknowable layout read as current (the safe side is plain).
        [Fact]
        public void UnresolvedSlot_EmptyId_UnknownId_NullResolver_AllPlain()
        {
            var layouts = Layouts(new Dictionary<string, int> { { "a", Layout2 } });

            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(Rp("a", "")), layouts,
                out string reason, out int slot, out _));
            Assert.Equal(RewindPointPlainRule.ReasonUnresolvedSlot, reason);
            Assert.Equal(1, slot);

            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(Rp("a", "ghost")), layouts,
                out reason, out slot, out string rec));
            Assert.Equal(RewindPointPlainRule.ReasonUnresolvedSlot, reason);
            Assert.Equal(1, slot);
            Assert.Equal("ghost", rec);

            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")), null, out reason, out slot, out _));
            Assert.Equal(RewindPointPlainRule.ReasonUnresolvedSlot, reason);
            Assert.Equal(-1, slot);

            Assert.True(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(null), layouts));
        }

        // catches: `<` widened to `<=` (every layout-2 point kept plain) or the comparison inverted.
        [Fact]
        public void LayoutComparison_IsStrictlyBelowTheFirstInertLayout()
        {
            Assert.Equal(2, RewindPointPlainRule.FirstLayoutOlderBuildsHoldInert);
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Layout2 } })));
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Layout2 + 1 } })));
            Assert.True(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Layout1 } })));
        }

        // catches: the rule compared with RecordingSchema.CurrentRecordingFormatVersion again.
        // At Current 1 (this step before the bump) no recording reads as old against Current,
        // so every point would compress and a 1.0.4 build, which loads layout-1 recordings,
        // would sweep each one as missing and seal the flight. Layout-1 slots stay plain at
        // every Current, Current 1 included; the authoring path is driven with real layout-1
        // recordings so the resolver the writer reads is the production one.
        [Fact]
        public void AllLayout1Slots_StayPlain_AtEveryCurrent_IncludingCurrent1()
        {
            Assert.True(RecordingSchema.CurrentRecordingFormatVersion >= 1);
            var a = new Recording { RecordingId = "rec_a", RecordingFormatVersion = Layout1 };
            var b = new Recording { RecordingId = "rec_b", RecordingFormatVersion = Layout1 };
            var slots = RewindPointAuthor.BuildSlotsFromRecordings(
                new List<(uint, Recording)> { (10u, a), (20u, b) }, null, out var ctx);
            var rp = new RewindPoint { RewindPointId = "rp_v1", ChildSlots = slots };

            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(rp),
                ctx.SlotRecordingLayoutResolver, out string reason, out int slot, out string rec));
            Assert.Equal(RewindPointPlainRule.ReasonOldLayoutSlot, reason);
            Assert.Equal(0, slot);
            Assert.Equal("rec_a", rec);

            a.RecordingFormatVersion = Layout2;
            b.RecordingFormatVersion = Layout2;
            RewindPointAuthor.BuildSlotsFromRecordings(
                new List<(uint, Recording)> { (10u, a), (20u, b) }, null, out var ctxV2);
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(rp), ctxV2.SlotRecordingLayoutResolver));
        }

        // ------------------------------------------------------------- the writer

        private string WriteRootQuicksave(string tempName, string body)
        {
            string src = Path.Combine(tempDir, tempName + ".sfs");
            File.WriteAllText(src, body);
            File.WriteAllText(Path.Combine(tempDir, tempName + ".loadmeta"), "meta");
            return src;
        }

        private string DestinationPath(string rpId)
        {
            string dir = Path.Combine(tempDir, "Parsek", "RewindPoints");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, rpId + ".sfs");
        }

        private const string QuicksaveBody = "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tUT = 100\n\t}\n}\n";

        // catches: the writer ignoring the rule (an older build loses a point it should keep);
        // the plain file must be the bytes SaveGame wrote.
        [Fact]
        public void Writer_SlotZeroOldLayout_StoresPlainBytes_AndLogsWhy()
        {
            var rp = Rp("rec_old", "rec_new");
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            var layouts = Layouts(new Dictionary<string, int> { { "rec_old", Layout1 }, { "rec_new", Layout2 } });

            Assert.True(RewindPointAuthor.TryStoreRootQuicksave(rp, src, dst, tempDir, "Parsek_TempRP_rp_r10",
                layouts, out string written, out long stored, out long raw));

            Assert.Equal(dst, written);
            Assert.True(File.Exists(dst));
            Assert.False(File.Exists(RewindFileContainer.CompressedPathFor(dst)));
            Assert.Equal(QuicksaveBody, File.ReadAllText(dst));
            Assert.Equal(stored, raw);
            Assert.False(File.Exists(src));
            Assert.Contains(logLines, l => l.Contains("[RewindSave]")
                && l.Contains("Rewind point kept plain: rp=rp_r10 reason=old-layout-slot slot=0 rec=rec_old"));
        }

        // catches: a current point stored plain, or the root copy / .loadmeta left behind.
        [Fact]
        public void Writer_AllSlotsLayout2_StoresCompressed_RecordKeepsTheLogicalName()
        {
            var rp = Rp("rec_a", "rec_b");
            rp.QuicksaveFilename = "Parsek/RewindPoints/rp_r10.sfs";
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            var layouts = Layouts(new Dictionary<string, int> { { "rec_a", Layout2 }, { "rec_b", Layout2 } });

            Assert.True(RewindPointAuthor.TryStoreRootQuicksave(rp, src, dst, tempDir, "Parsek_TempRP_rp_r10",
                layouts, out string written, out long stored, out long raw));

            string gz = RewindFileContainer.CompressedPathFor(dst);
            Assert.Equal(gz, written);
            Assert.True(File.Exists(gz));
            Assert.False(File.Exists(dst));
            Assert.Equal(QuicksaveBody, System.Text.Encoding.UTF8.GetString(RewindFileContainer.ReadPlainBytes(gz)));
            Assert.Equal(QuicksaveBody.Length, raw);
            Assert.Equal(new FileInfo(gz).Length, stored);
            Assert.False(File.Exists(src));
            Assert.False(File.Exists(Path.Combine(tempDir, "Parsek_TempRP_rp_r10.loadmeta")));
            Assert.Equal("Parsek/RewindPoints/rp_r10.sfs", rp.QuicksaveFilename);
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind point kept plain"));
        }

        // catches: a write over an existing point file (either stored name).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Writer_DestinationAlreadyStored_RefusesAndKeepsBothFiles(bool existingCompressed)
        {
            var rp = Rp("rec_a");
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            string existing = existingCompressed ? RewindFileContainer.CompressedPathFor(dst) : dst;
            File.WriteAllText(existing, "older point");

            Assert.False(RewindPointAuthor.TryStoreRootQuicksave(rp, src, dst, tempDir, "Parsek_TempRP_rp_r10",
                Layouts(new Dictionary<string, int> { { "rec_a", Layout2 } }), out _, out _, out _));

            Assert.Equal("older point", File.ReadAllText(existing));
            Assert.True(File.Exists(src));
            Assert.Contains(logLines, l => l.Contains("[ERROR]") && l.Contains("Failed rp=rp_r10 reason=destination-exists"));
        }

        // catches: a failed compressed write losing the point instead of falling back to plain.
        [Fact]
        public void Writer_CompressedWriteFails_FallsBackToPlain()
        {
            var rp = Rp("rec_a");
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            // A directory standing at the compressed write's temp name makes the write fail.
            Directory.CreateDirectory(RewindFileContainer.CompressedPathFor(dst) + FileIOUtils.SafeWriteTempSuffix);

            Assert.True(RewindPointAuthor.TryStoreRootQuicksave(rp, src, dst, tempDir, "Parsek_TempRP_rp_r10",
                Layouts(new Dictionary<string, int> { { "rec_a", Layout2 } }), out string written, out _, out _));

            Assert.Equal(dst, written);
            Assert.Equal(QuicksaveBody, File.ReadAllText(dst));
            Assert.False(File.Exists(RewindFileContainer.CompressedPathFor(dst)));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Rewind point compression failed")
                && l.Contains("kept plain: rp=rp_r10"));
        }

        // catches: the point writer deleting the root copy after a compressed copy that does not
        // read back as the plain bytes (the shared helper's read-back must cover this writer too).
        [Fact]
        public void Writer_CompressedCopyFailsReadBack_DeletesItAndFallsBackToPlain()
        {
            var rp = Rp("rec_a");
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            RewindFileContainer.AfterCompressedWriteForTesting = path =>
            {
                byte[] stored = File.ReadAllBytes(path);
                stored[RewindFileContainer.HeaderLength + 2] ^= 0x55;
                File.WriteAllBytes(path, stored);
            };

            Assert.True(RewindPointAuthor.TryStoreRootQuicksave(rp, src, dst, tempDir, "Parsek_TempRP_rp_r10",
                Layouts(new Dictionary<string, int> { { "rec_a", Layout2 } }), out string written, out _, out _));

            Assert.Equal(dst, written);
            Assert.Equal(QuicksaveBody, File.ReadAllText(dst));
            Assert.False(File.Exists(RewindFileContainer.CompressedPathFor(dst)));
            Assert.False(File.Exists(src));
            Assert.Contains(logLines, l => l.Contains("[WARN][RewindFile]") && l.Contains("failed its read-back"));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Rewind point compression failed (verify-failed: ")
                && l.Contains("kept plain: rp=rp_r10"));
        }

        // ------------------------------------------------------------- the slot builder

        // catches: the authoring sites not handing the writer the slots' layouts (every point plain)
        // or handing it the wrong recording's layout.
        [Fact]
        public void BuildSlotsFromRecordings_CarriesEachSlotsLayout_AndPid()
        {
            var parent = new Recording { RecordingId = "rec_parent", RecordingFormatVersion = Layout1 };
            var child = new Recording { RecordingId = "rec_child", RecordingFormatVersion = Layout2 };
            var skipped = new Recording { RecordingId = "rec_skipped" };
            var pairs = new List<(uint, Recording)> { (10u, parent), (20u, child), (30u, skipped), (40u, null) };

            var slots = RewindPointAuthor.BuildSlotsFromRecordings(pairs, new List<uint> { 10u, 20u, 40u }, out var ctx);

            Assert.Equal(2, slots.Count);
            Assert.Equal("rec_parent", slots[0].OriginChildRecordingId);
            Assert.Equal(0, slots[0].SlotIndex);
            Assert.Equal("rec_child", slots[1].OriginChildRecordingId);
            Assert.Equal(1, slots[1].SlotIndex);
            Assert.Equal(10u, ctx.RecordingResolver("rec_parent"));
            Assert.Equal(20u, ctx.RecordingResolver("rec_child"));
            Assert.Null(ctx.RecordingResolver("rec_skipped"));
            Assert.Equal(Layout1, ctx.SlotRecordingLayoutResolver("rec_parent"));
            Assert.Equal(Layout2, ctx.SlotRecordingLayoutResolver("rec_child"));
            Assert.Null(ctx.SlotRecordingLayoutResolver("rec_skipped"));

            var rp = new RewindPoint { RewindPointId = "rp_built", ChildSlots = slots };
            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(rp), ctx.SlotRecordingLayoutResolver,
                out string reason, out int slot, out _));
            Assert.Equal(RewindPointPlainRule.ReasonOldLayoutSlot, reason);
            Assert.Equal(0, slot);

            parent.RecordingFormatVersion = Layout2;
            RewindPointAuthor.BuildSlotsFromRecordings(pairs, null, out var ctxAll);
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(rp), ctxAll.SlotRecordingLayoutResolver));
        }

        // ------------------------------------------------------------- 8.6.4 replay

        // catches: an older build (which reads only <rpId>.sfs) concluding the open slot of a point
        // whose slot names an older-layout recording: R10 must have kept it plain, so the older
        // build finds the file, its sweep concludes nothing and its reaper keeps the point.
        [Fact]
        public void Replay_OldLayoutSlotPoint_AnOlderBuildKeepsItOpen()
        {
            var tip = new Recording
            {
                RecordingId = "rec_open",
                MergeState = MergeState.CommittedProvisional,
                RecordingFormatVersion = Layout1,
            };
            RecordingStore.AddCommittedInternal(tip);
            var rp = Rp("rec_open");
            rp.QuicksaveFilename = "Parsek/RewindPoints/rp_r10.sfs";
            var scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint> { rp },
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            // The write, as the split authors it: the slot's layout comes from its recording.
            RewindPointAuthor.BuildSlotsFromRecordings(
                new List<(uint, Recording)> { (10u, tip) }, null, out var ctx);
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string plain = DestinationPath(rp.RewindPointId);
            Assert.True(RewindPointAuthor.TryStoreRootQuicksave(rp, src, plain, tempDir, "Parsek_TempRP_rp_r10",
                ctx.SlotRecordingLayoutResolver, out _, out _, out _));

            // An older build sees only <rpId>.sfs: a compressed file is invisible to it.
            string gz = RewindFileContainer.CompressedPathFor(plain);
            if (File.Exists(gz))
                File.Move(gz, gz + ".unreadable-by-an-older-build");
            RewindPointReaper.ResolveQuicksaveAbsolutePathForTesting = id => id == "rp_r10" ? plain : null;
            RewindPointReaper.ReleaseQuicksaveForTesting = _ => true;

            Assert.Equal(0, LoadTimeSweep.SweepMissingRewindPointQuicksaves(scenario));
            Assert.Equal(0, RewindPointReaper.ReapOrphanedRPs());

            Assert.Equal(MergeState.CommittedProvisional, tip.MergeState);
            Assert.Single(scenario.RewindPoints);
            Assert.True(File.Exists(plain));
            Assert.DoesNotContain(logLines, l => l.Contains("Missing rewind-point quicksave concluded"));
        }
    }
}
