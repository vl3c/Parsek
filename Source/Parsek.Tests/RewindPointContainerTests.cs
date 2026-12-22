using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// design-recorder-format-step.md 8.6.3: every site that checks for, reads or deletes a
    /// Re-Fly point's file reads <c>&lt;rpId&gt;.sfs.gz</c> as the point's file while the record
    /// keeps the logical <c>&lt;rpId&gt;.sfs</c>, and a damaged compressed point refuses the
    /// Re-Fly with one message and keeps both the record and the file (ruling R9).
    /// </summary>
    [Collection("Sequential")]
    public class RewindPointContainerTests : IDisposable
    {
        private const string RpId = "rp_gz";
        private const string LogicalName = "Parsek/RewindPoints/rp_gz.sfs";
        private const string QuicksaveBody =
            "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tversion = B\n\t\tUT = 100\n\t}\n}\n";

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly GameScenes previousScene;
        private readonly string saveRoot;

        public RewindPointContainerTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (message, _) => screenMessages.Add(message);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = null;
            RewindInvoker.NowUtProviderForTesting = () => 500.0;
            RewindPointReaper.ResetTestOverrides();
            RevertInterceptor.ResetTestOverrides();
            ParsekFileCollector.ResetForTesting();

            previousScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-rp-gz-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(saveRoot, "Parsek", "RewindPoints"));
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = previousScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = null;
            RewindInvoker.NowUtProviderForTesting = null;
            RewindPointReaper.ResetTestOverrides();
            RevertInterceptor.ResetTestOverrides();
            ParsekFileCollector.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            try { if (Directory.Exists(saveRoot)) Directory.Delete(saveRoot, true); }
            catch { }
        }

        private string PlainPath => Path.Combine(saveRoot, "Parsek", "RewindPoints", RpId + ".sfs");
        private string CompressedPath => RewindFileContainer.CompressedPathFor(PlainPath);

        /// <summary>Stores the point the way the writer does for a current-layout point.</summary>
        private string StoreCompressed(string body = QuicksaveBody)
        {
            string src = Path.Combine(saveRoot, "Parsek_TempRP_" + RpId + ".sfs");
            File.WriteAllText(src, body);
            Assert.True(RewindFileContainer.TryWriteCompressedFromPlain(src, PlainPath, out _, out string reason), reason);
            File.Delete(src);
            Assert.False(File.Exists(PlainPath));
            return CompressedPath;
        }

        private void FlipCrc(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            bytes[bytes.Length - 8] ^= 0x01;
            File.WriteAllBytes(path, bytes);
        }

        private static RewindPoint Rp()
            => new RewindPoint
            {
                RewindPointId = RpId,
                BranchPointId = "bp_gz",
                SessionProvisional = false,
                UT = 100.0,
                QuicksaveFilename = LogicalName,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rec_a", Controllable = true },
                    new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "rec_b", Controllable = true },
                },
            };

        private ParsekScenario InstallScenario(RewindPoint rp)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint> { rp },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        // ------------------------------------------------------------- path resolution

        // catches: the resolver reading only <rpId>.sfs (every compressed point reads as missing).
        [Fact]
        public void ResolveRewindPointQuicksavePath_FindsEitherStoredName_RecordUnchanged()
        {
            var rp = Rp();
            Assert.Null(RecordingPaths.ResolveRewindPointQuicksavePath(rp.QuicksaveFilename));

            StoreCompressed();
            Assert.Equal(Path.GetFullPath(CompressedPath), RecordingPaths.ResolveRewindPointQuicksavePath(rp.QuicksaveFilename));
            Assert.Equal(Path.GetFullPath(CompressedPath), RewindInvoker.ResolveStoredQuicksavePath(rp));
            Assert.Equal(Path.GetFullPath(PlainPath), RewindInvoker.ResolveAbsoluteQuicksavePath(rp));
            Assert.Equal(LogicalName, rp.QuicksaveFilename);
        }

        // ------------------------------------------------------------- the gate

        // catches: CanInvoke's existence check or deep parse blind to the compressed name.
        [Fact]
        public void CanInvoke_CompressedPoint_Passes()
        {
            var rp = Rp();
            InstallScenario(rp);
            StoreCompressed();

            Assert.True(RewindInvoker.CanInvoke(rp, out string reason), reason);
            Assert.False(rp.Corrupted);
        }

        // catches: the deep parse reading the gzip bytes instead of the save (a compressed point
        // whose craft lost a part would be offered and then fail inside the load).
        [Fact]
        public void CanInvoke_CompressedPointWithAMissingPart_RefusesNamingThePart()
        {
            var rp = Rp();
            InstallScenario(rp);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = name => name != "gonePart";
            StoreCompressed("GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tPART\n\t\t\t{\n"
                + "\t\t\t\tname = gonePart\n\t\t\t}\n\t\t}\n\t}\n}\n");

            Assert.False(RewindInvoker.CanInvoke(rp, out string reason));
            Assert.Equal("Missing parts: gonePart", reason);
            Assert.False(rp.Corrupted);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("Missing parts: gonePart") && l.Contains("(not marked Corrupted)"));
        }

        // catches (todo MISSING-MOD-DISABLES-REWIND-POINT): one start without a part mod closing a
        // healthy point for good.
        [Fact]
        public void CanInvoke_MissingPartThatComesBack_MakesThePointUsableAgain()
        {
            var rp = Rp();
            InstallScenario(rp);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = name => name != "modPart";
            StoreCompressed("GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tPART\n\t\t\t{\n"
                + "\t\t\t\tname = modPart\n\t\t\t}\n\t\t}\n\t}\n}\n");
            Assert.False(RewindInvoker.CanInvoke(rp, out _));

            // The save is written and read, the game restarts, the mod is back.
            var saved = new ConfigNode("X");
            rp.SaveInto(saved);
            RewindPoint reloaded = RewindPoint.LoadFrom(saved.GetNodes()[0]);
            InstallScenario(reloaded);
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;

            Assert.True(RewindInvoker.CanInvoke(reloaded, out string reason), reason);
        }

        // catches: a mark an older version saved (it wrote no reason) keeping a healthy point
        // closed, or the drop reaching a mark nothing sets again.
        [Fact]
        public void DropRecheckableCorruptedMarks_DropsOnlyWhatTheGateJudgesAgain()
        {
            RewindPoint healthy = Rp(), allSlotsDisabled = Rp(), fileGone = Rp(), unmarked = Rp();
            healthy.Corrupted = allSlotsDisabled.Corrupted = fileGone.Corrupted = true;
            foreach (ChildSlot slot in allSlotsDisabled.ChildSlots)
                slot.Disabled = true;
            fileGone.QuicksaveFilename = null;

            Assert.Equal(1, ParsekScenario.DropRecheckableCorruptedMarks(
                new List<RewindPoint> { healthy, allSlotsDisabled, fileGone, unmarked, null }));

            Assert.False(healthy.Corrupted);
            Assert.True(allSlotsDisabled.Corrupted);
            Assert.True(fileGone.Corrupted);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Corrupted mark dropped for a new check"));

            // A damaged file is marked again by the gate's next question.
            InstallScenario(healthy);
            FlipCrc(StoreCompressed());
            Assert.False(RewindInvoker.CanInvoke(healthy, out _));
            Assert.True(healthy.Corrupted);
        }

        // catches: a damaged compressed point offered for Re-Fly (or deleted) instead of refused.
        [Fact]
        public void CanInvoke_DamagedCompressedPoint_RefusesAsDamaged_KeepsTheFile()
        {
            var rp = Rp();
            InstallScenario(rp);
            FlipCrc(StoreCompressed());
            byte[] before = File.ReadAllBytes(CompressedPath);

            Assert.False(RewindInvoker.CanInvoke(rp, out string reason));
            Assert.Equal("Quicksave file is damaged (crc-mismatch)", reason);
            Assert.True(rp.Corrupted);
            Assert.Equal(LogicalName, rp.QuicksaveFilename);
            Assert.Equal(before, File.ReadAllBytes(CompressedPath));
        }

        // catches: a healthy compressed point disabled for good because its expanded copy could
        // not be written to the system temp folder (disk full, permissions): not damage.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CanInvoke_ExpandedCopyWriteFails_RefusesWithoutMarkingCorrupted(bool unauthorized)
        {
            var rp = Rp();
            InstallScenario(rp);
            StoreCompressed();
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = (path, bytes) =>
            {
                if (unauthorized)
                    throw new UnauthorizedAccessException("temp folder read-only");
                throw new IOException("There is not enough space on the disk");
            };

            Assert.False(RewindInvoker.CanInvoke(rp, out string reason));
            string message = unauthorized ? "temp folder read-only" : "There is not enough space on the disk";
            Assert.Equal("Quicksave file could not be read (" + message + ")", reason);
            Assert.False(rp.Corrupted);
            Assert.Equal(LogicalName, rp.QuicksaveFilename);
            Assert.True(File.Exists(CompressedPath));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("Precondition failed: rp=rp_gz reason='Quicksave file could not be read (")
                && l.Contains("not marked Corrupted"));
            Assert.DoesNotContain(logLines, l => l.Contains("(marked Corrupted)"));

            // The failure is not sticky: once the write works the next check passes.
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = null;
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            Assert.True(RewindInvoker.CanInvoke(rp, out reason), reason);
            Assert.False(rp.Corrupted);
        }

        // ------------------------------------------------- the check an open window repeats

        private const string OnePartBody =
            "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tPART\n\t\t\t{\n\t\t\t\tname = modPart\n\t\t\t}\n\t\t}\n\t}\n}\n";

        private int partLookups;
        private bool partExists = true;

        private RewindPoint StoreOnePartPoint()
        {
            RewindPoint rp = Rp();
            InstallScenario(rp);
            StoreCompressed(OnePartBody);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => { partLookups++; return partExists; };
            return rp;
        }

        private static void AgeCheckBySeconds(RewindPoint rp, double seconds)
        {
            RewindInvoker.PreconditionResult aged = RewindInvoker.PreconditionCache.Get(rp).Value;
            aged.CheckedAtUtc = DateTime.UtcNow.AddSeconds(-seconds);
            RewindInvoker.PreconditionCache.Store(rp, aged);
        }

        // Todo REWIND-SAVES-REREAD-EACH-MINUTE. catches: a window left open re-parsing every
        // unchanged point each minute.
        [Fact]
        public void CanInvoke_UnchangedPointThatPassed_IsNotReadAgainAMinuteLater()
        {
            RewindPoint rp = StoreOnePartPoint();
            Assert.True(RewindInvoker.CanInvoke(rp, out string reason), reason);
            Assert.Equal(1, partLookups);

            AgeCheckBySeconds(rp, 61);
            Assert.True(RewindInvoker.CanInvoke(rp, out reason), reason);
            Assert.True(RewindInvoker.CanInvoke(rp, out reason), reason);
            Assert.Equal(1, partLookups);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Precondition kept without a read: rp=rp_gz file unchanged"));
        }

        // The other direction: length, write time and which file is stored each bring a fresh read.
        [Theory]
        [InlineData("length")]
        [InlineData("time")]
        [InlineData("plain")]
        public void CanInvoke_PointFileChanged_IsReadAgainAMinuteLater(string change)
        {
            RewindPoint rp = StoreOnePartPoint();
            Assert.True(RewindInvoker.CanInvoke(rp, out string reason), reason);
            DateTime written = File.GetLastWriteTimeUtc(CompressedPath);
            if (change == "length")
            {
                File.Delete(CompressedPath);
                StoreCompressed(OnePartBody.Replace("modPart", "modPartOfAnotherAndLongerName.v2"));
                File.SetLastWriteTimeUtc(CompressedPath, written);
            }
            else if (change == "time")
                File.SetLastWriteTimeUtc(CompressedPath, written.AddSeconds(5));
            else
            {
                File.WriteAllText(PlainPath, OnePartBody);
                File.Delete(CompressedPath);
            }
            partExists = false;

            AgeCheckBySeconds(rp, 61);
            Assert.False(RewindInvoker.CanInvoke(rp, out reason));
            Assert.Equal(2, partLookups);
        }

        // Loaded parts change only with a restart, so a missing part is an answer about the same
        // file too: kept while the file is unchanged, read again once it is not. The mark is
        // taken off by hand because a marked point never reaches the cache.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CanInvoke_PointWithAMissingPart_IsReadAgainOnlyWhenItsFileChanged(bool fileChanged)
        {
            RewindPoint rp = StoreOnePartPoint();
            partExists = false;
            Assert.False(RewindInvoker.CanInvoke(rp, out string reason));
            Assert.Equal("Missing parts: modPart", reason);
            Assert.Equal(1, partLookups);

            rp.Corrupted = false;
            if (fileChanged)
                File.SetLastWriteTimeUtc(CompressedPath, File.GetLastWriteTimeUtc(CompressedPath).AddSeconds(5));
            AgeCheckBySeconds(rp, 61);
            Assert.False(RewindInvoker.CanInvoke(rp, out reason));
            Assert.Equal("Missing parts: modPart", reason);
            Assert.Equal(fileChanged ? 2 : 1, partLookups);

            // The next scene, or the next start with the mod back, asks the file.
            rp.Corrupted = false;
            RewindInvoker.PreconditionCache.ClearAll();
            partExists = true;
            Assert.True(RewindInvoker.CanInvoke(rp, out reason), reason);
        }

        // A file that could not be read is asked again after its minute although it is the same.
        [Fact]
        public void CanInvoke_PointThatCouldNotBeRead_IsReadAgainAMinuteLater()
        {
            RewindPoint rp = StoreOnePartPoint();
            int reads = 0;
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = (path, bytes) =>
            {
                reads++;
                throw new IOException("disk full");
            };
            Assert.False(RewindInvoker.CanInvoke(rp, out _));
            Assert.False(RewindInvoker.CanInvoke(rp, out _));
            Assert.Equal(1, reads);

            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = null;
            AgeCheckBySeconds(rp, 61);
            Assert.True(RewindInvoker.CanInvoke(rp, out string reason), reason);
            Assert.Equal(1, partLookups);
        }

        // A scene unload drops the answer; the next scene reads the file.
        [Fact]
        public void CanInvoke_AfterTheCacheIsCleared_ReadsAgain()
        {
            RewindPoint rp = StoreOnePartPoint();
            Assert.True(RewindInvoker.CanInvoke(rp, out _));
            RewindInvoker.PreconditionCache.ClearAll();
            Assert.True(RewindInvoker.CanInvoke(rp, out _));
            Assert.Equal(2, partLookups);
        }

        [Fact]
        public void IsReadEnvironmentFailure_IoAndAccessOnly()
        {
            Assert.True(RewindPointQuicksaveReader.IsReadEnvironmentFailure(new IOException("x")));
            Assert.True(RewindPointQuicksaveReader.IsReadEnvironmentFailure(new FileNotFoundException("x")));
            Assert.True(RewindPointQuicksaveReader.IsReadEnvironmentFailure(new UnauthorizedAccessException("x")));
            Assert.False(RewindPointQuicksaveReader.IsReadEnvironmentFailure(
                new RewindFileDamagedException(RewindFileContainer.ReasonCrcMismatch)));
            Assert.False(RewindPointQuicksaveReader.IsReadEnvironmentFailure(new InvalidDataException("x")));
            Assert.False(RewindPointQuicksaveReader.IsReadEnvironmentFailure(new NullReferenceException()));
            Assert.False(RewindPointQuicksaveReader.IsReadEnvironmentFailure(null));
        }

        // ------------------------------------------------------------- staging

        // catches: the staging copy handing LoadGame the gzip bytes instead of the save.
        [Fact]
        public void CopyQuicksaveToSaveRoot_ExpandsByteIdentically_AndLogs()
        {
            var rp = Rp();
            StoreCompressed();

            RewindInvoker.CopyQuicksaveToSaveRoot(rp, "sess_x", out string tempPath, out string loadName);

            Assert.Equal("Parsek_Rewind_sess_x", loadName);
            Assert.Equal(Path.Combine(saveRoot, "Parsek_Rewind_sess_x.sfs"), tempPath);
            Assert.Equal(Encoding.UTF8.GetBytes(QuicksaveBody), File.ReadAllBytes(tempPath));
            Assert.True(File.Exists(CompressedPath), "the stored point stays");
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind point expanded: rp=rp_gz stored=")
                && l.Contains("raw=" + QuicksaveBody.Length) && l.Contains("crc=ok"));
        }

        // catches: a plain point (R10, or written before the update) no longer staged as before.
        [Fact]
        public void CopyQuicksaveToSaveRoot_PlainPoint_CopiedAsBefore_NoExpandLine()
        {
            var rp = Rp();
            File.WriteAllText(PlainPath, QuicksaveBody);

            RewindInvoker.CopyQuicksaveToSaveRoot(rp, "sess_p", out string tempPath, out _);

            Assert.Equal(QuicksaveBody, File.ReadAllText(tempPath));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewind point expanded"));
        }

        // catches: HandleQuicksaveMissing clearing the record of a point whose file is the .gz.
        [Fact]
        public void HandleQuicksaveMissing_CompressedPoint_KeepsTheRecord_MissingPoint_ClearsIt()
        {
            var rp = Rp();
            StoreCompressed();
            RewindInvoker.HandleQuicksaveMissing(rp);
            Assert.Equal(LogicalName, rp.QuicksaveFilename);
            Assert.False(rp.Corrupted);

            File.Delete(CompressedPath);
            RewindInvoker.HandleQuicksaveMissing(rp);
            Assert.Null(rp.QuicksaveFilename);
            Assert.True(rp.Corrupted);
        }

        // catches (R9): a point damaged after the cached gate check either loads nothing silently,
        // posts two messages, or loses its record / file.
        [Fact]
        public void DamagedPoint_AtClick_PostsOneMessage_AndKeepsTheRecord()
        {
            var rp = Rp();
            InstallScenario(rp);
            StoreCompressed();
            Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out string reason), reason);
            FlipCrc(CompressedPath);
            byte[] damaged = File.ReadAllBytes(CompressedPath);

            RewindInvoker.StartInvoke(rp, rp.ChildSlots[0]);

            Assert.Equal(new[] { RewindInvoker.ReFlyPointDamagedMessage }, screenMessages.ToArray());
            Assert.Equal("Cannot Re-Fly: the saved game for this separation is damaged", screenMessages[0]);
            Assert.False(RewindInvokeContext.Pending);
            Assert.Equal(LogicalName, rp.QuicksaveFilename);
            Assert.Equal(damaged, File.ReadAllBytes(CompressedPath));
            Assert.Empty(Directory.GetFiles(saveRoot, "Parsek_Rewind_*.sfs"));
            Assert.Contains(logLines, l => l.Contains("[ERROR]")
                && l.Contains("Rewind point damaged: rp=rp_gz reason=crc-mismatch"));
        }

        // ------------------------------------------------------------- Discard Re-fly

        // catches: Discard Re-fly ending the session and then refusing the load of a compressed point.
        [Fact]
        public void RevertInterceptor_QuicksaveExists_FindsTheCompressedPoint()
        {
            var rp = Rp();
            Assert.False(RevertInterceptor.QuicksaveExists(rp));
            StoreCompressed();
            Assert.True(RevertInterceptor.QuicksaveExists(rp));
        }

        // ------------------------------------------------------------- the invoke hold reload

        // catches: the Re-Fly invoke hold reload reading only <rpId>.sfs (missed by 8.6.3's list).
        [Fact]
        public void ReadRewindPointFlightState_ReadsTheCompressedPoint()
        {
            var rp = Rp();
            var scenario = InstallScenario(rp);
            StoreCompressed();
            var expandedCopies = new List<string>();
            RewindPointQuicksaveReader.WriteExpandedCopyForTesting = (path, bytes) =>
            {
                expandedCopies.Add(path);
                File.WriteAllBytes(path, bytes);
            };

            ConfigNode flightState = ParsekFlightPlaybackHost.ReadRewindPointFlightState(scenario, RpId);

            Assert.NotNull(flightState);
            Assert.Equal("B", flightState.GetValue("version"));
            Assert.Empty(Directory.GetFiles(saveRoot, "*.sfs", SearchOption.TopDirectoryOnly));
            // The expanded copy went to the system temp folder and was deleted after the read.
            Assert.Single(expandedCopies);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(expandedCopies[0]));
            Assert.False(File.Exists(expandedCopies[0]), "the expanded temp copy was not deleted");
        }

        // ------------------------------------------------------------- the load-time sweep

        // catches: the missing-quicksave sweep sealing and reaping every compressed point.
        [Fact]
        public void LoadTimeSweep_CompressedPoint_ConcludesNothing_MissingPoint_Seals()
        {
            var tip = new Recording { RecordingId = "rec_a", MergeState = MergeState.CommittedProvisional };
            RecordingStore.AddCommittedInternal(tip);
            var rp = Rp();
            rp.ChildSlots.RemoveAt(1);
            var scenario = InstallScenario(rp);
            RewindPointReaper.ReleaseQuicksaveForTesting = _ => true;
            RewindPointReaper.ResolveQuicksaveAbsolutePathForTesting = id => id == RpId ? PlainPath : null;
            StoreCompressed();

            Assert.Equal(0, LoadTimeSweep.SweepMissingRewindPointQuicksaves(scenario));
            Assert.Equal(MergeState.CommittedProvisional, tip.MergeState);
            Assert.Single(scenario.RewindPoints);

            File.Delete(CompressedPath);
            LoadTimeSweep.SweepMissingRewindPointQuicksaves(scenario);
            Assert.Equal(MergeState.Immutable, tip.MergeState);
            Assert.Contains(logLines, l => l.Contains("Missing rewind-point quicksave concluded slot=0 rp=rp_gz"));
        }

        // ------------------------------------------------------------- the file collector

        // catches: the collector keeping or deleting by the .sfs name only (a referenced .gz deleted,
        // an unreferenced one kept forever) or leaving a crashed compressed write's temp.
        [Fact]
        public void Collector_ReferencedGzKept_UnreferencedGzAndWriteTempCollected()
        {
            ParsekFileCollector.SaveDirectoryOverrideForTesting = saveRoot;
            File.WriteAllText(Path.Combine(saveRoot, "persistent.sfs"),
                "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tREWIND_POINTS\n\t\t{\n"
                + "\t\t\tPOINT\n\t\t\t{\n\t\t\t\trewindPointId = rp_gz\n\t\t\t}\n\t\t}\n\t}\n}\n");
            var scenario = new ParsekScenario { RewindPoints = new List<RewindPoint>() };
            ParsekScenario.SetInstanceForTesting(scenario);
            string dir = Path.Combine(saveRoot, "Parsek", "RewindPoints");
            string kept = StoreCompressed();
            string orphanGz = Path.Combine(dir, "rp_orphan.sfs.gz");
            string orphanPlain = Path.Combine(dir, "rp_orphan2.sfs");
            string writeTemp = Path.Combine(dir, "rp_crashed.sfs.gz.tmp");
            string unrelated = Path.Combine(dir, "notes.txt");
            File.WriteAllBytes(orphanGz, File.ReadAllBytes(kept));
            File.WriteAllText(orphanPlain, QuicksaveBody);
            File.WriteAllText(writeTemp, "partial");
            File.WriteAllText(unrelated, "x");

            var result = ParsekFileCollector.Run("test", scenario);

            Assert.True(result.Ran);
            Assert.True(File.Exists(kept));
            Assert.False(File.Exists(orphanGz));
            Assert.False(File.Exists(orphanPlain));
            Assert.False(File.Exists(writeTemp));
            Assert.True(File.Exists(unrelated));
            Assert.Equal(2, result.RewindPointFilesDeleted);
            Assert.Contains(logLines, l => l.Contains("Rewind point file collected: rp=rp_orphan file=rp_orphan.sfs.gz"));
        }

        [Theory]
        [InlineData("rp_1.sfs", "rp_1")]
        [InlineData("rp_1.sfs.gz", "rp_1")]
        [InlineData("rp_1.sfs.gz.tmp", null)]
        [InlineData("rp_1.sfs.tmp", null)]
        [InlineData("rp_1.txt", null)]
        public void RewindPointFileId_StemsEitherStoredName(string fileName, string expected)
        {
            Assert.Equal(expected, ParsekFileCollector.RewindPointFileId(fileName));
        }
    }
}
