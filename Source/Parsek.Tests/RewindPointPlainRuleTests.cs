using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Ruling R10 (design-recorder-format-step.md 8.6.3, 8.6.4): a Re-Fly point whose slots name
    /// a recording of an older layout is stored plain, so an older build keeps it open; every
    /// other point is stored compressed. The pure rule, its wiring into the writer, the slot
    /// builder that feeds it the layouts, and the 8.6.4 replay (an older build reading the
    /// plain point concludes nothing).
    /// </summary>
    [Collection("Sequential")]
    public class RewindPointPlainRuleTests : IDisposable
    {
        private const int Current = RecordingSchema.CurrentRecordingFormatVersion;
        private const int Old = RecordingSchema.CurrentRecordingFormatVersion - 1;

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

        // catches: a point whose slots all name current-layout recordings kept plain (no space saved).
        [Fact]
        public void AllSlotsCurrent_Compressed()
        {
            var layouts = Layouts(new Dictionary<string, int> { { "a", Current }, { "b", Current }, { "c", Current } });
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
            var map = new Dictionary<string, int> { { "a", Current }, { "b", Current }, { "c", Current } };
            map[ids[oldIndex]] = Old;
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
            var layouts = Layouts(new Dictionary<string, int> { { "a", Current } });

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

        // catches: `<` widened to `<=` (every current point kept plain) or the comparison inverted.
        [Fact]
        public void LayoutComparison_IsStrictlyBelowCurrent()
        {
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Current } })));
            Assert.False(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Current + 1 } })));
            Assert.True(PlainOf(RewindPointAuthor.SlotOriginRecordingIds(Rp("a")),
                Layouts(new Dictionary<string, int> { { "a", Old } })));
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
            var layouts = Layouts(new Dictionary<string, int> { { "rec_old", Old }, { "rec_new", Current } });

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
        public void Writer_AllSlotsCurrent_StoresCompressed_RecordKeepsTheLogicalName()
        {
            var rp = Rp("rec_a", "rec_b");
            rp.QuicksaveFilename = "Parsek/RewindPoints/rp_r10.sfs";
            string src = WriteRootQuicksave("Parsek_TempRP_rp_r10", QuicksaveBody);
            string dst = DestinationPath(rp.RewindPointId);
            var layouts = Layouts(new Dictionary<string, int> { { "rec_a", Current }, { "rec_b", Current } });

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
                Layouts(new Dictionary<string, int> { { "rec_a", Current } }), out _, out _, out _));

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
                Layouts(new Dictionary<string, int> { { "rec_a", Current } }), out string written, out _, out _));

            Assert.Equal(dst, written);
            Assert.Equal(QuicksaveBody, File.ReadAllText(dst));
            Assert.False(File.Exists(RewindFileContainer.CompressedPathFor(dst)));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Rewind point compression failed")
                && l.Contains("kept plain: rp=rp_r10"));
        }

        // ------------------------------------------------------------- the slot builder

        // catches: the authoring sites not handing the writer the slots' layouts (every point plain)
        // or handing it the wrong recording's layout.
        [Fact]
        public void BuildSlotsFromRecordings_CarriesEachSlotsLayout_AndPid()
        {
            var parent = new Recording { RecordingId = "rec_parent", RecordingFormatVersion = Old };
            var child = new Recording { RecordingId = "rec_child" };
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
            Assert.Equal(Old, ctx.SlotRecordingLayoutResolver("rec_parent"));
            Assert.Equal(Current, ctx.SlotRecordingLayoutResolver("rec_child"));
            Assert.Null(ctx.SlotRecordingLayoutResolver("rec_skipped"));

            var rp = new RewindPoint { RewindPointId = "rp_built", ChildSlots = slots };
            Assert.True(RewindPointPlainRule.MustWritePlain(RewindPointAuthor.SlotOriginRecordingIds(rp), ctx.SlotRecordingLayoutResolver,
                out string reason, out int slot, out _));
            Assert.Equal(RewindPointPlainRule.ReasonOldLayoutSlot, reason);
            Assert.Equal(0, slot);

            parent.RecordingFormatVersion = Current;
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
                RecordingFormatVersion = Old,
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
