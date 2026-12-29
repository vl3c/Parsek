using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek
{
    internal static class RecordingSidecarStore
    {
        // VesselLaunchIdentity hydrates a dropped end snapshot through a rule this store
        // installs, so that pure identity module does not reference the sidecar I/O.
        private static readonly bool launchIdentityHydrateRuleInstalled = EnsureLaunchIdentityHydrateRuleInstalled();

        internal static bool LaunchIdentityHydrateRuleInstalledForTesting => launchIdentityHydrateRuleInstalled;

        /// <summary>Idempotent installer for <see cref="VesselLaunchIdentity.SnapshotHydrateRule"/>.
        /// Returns true so a static field initialiser can call it.</summary>
        internal static bool EnsureLaunchIdentityHydrateRuleInstalled()
        {
            VesselLaunchIdentity.SnapshotHydrateRule = TryHydrateVesselSnapshotFromSidecar;
            return true;
        }

        internal static bool SaveRecordingFiles(Recording rec, bool incrementEpoch = true)
        {
            if (rec == null)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles called with null recording saveFolder='{SafeSaveFolderForSidecarLog()}'");
                return false;
            }
            if (!RecordingPaths.ValidateRecordingId(rec.RecordingId))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles rejected invalid recording id '{rec.RecordingId}' " +
                        $"saveFolder='{SafeSaveFolderForSidecarLog()}'");
                return false;
            }

            try
            {
                string dir = RecordingPaths.EnsureRecordingsDirectory();
                if (dir == null)
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Warn("RecordingStore",
                            $"SaveRecordingFiles could not resolve recordings directory " +
                            $"{FormatSidecarContext(rec)}");
                    return false;
                }

                // Save .prec trajectory file
                string precPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
                if (string.IsNullOrEmpty(precPath))
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Warn("RecordingStore",
                            $"SaveRecordingFiles could not resolve trajectory path " +
                            $"{FormatSidecarContext(rec)} fileKind=trajectory");
                    return false;
                }

                // Save _vessel.craft (always rewrite — snapshot can be mutated by spawn offset)
                string vesselPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
                if (string.IsNullOrEmpty(vesselPath))
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Warn("RecordingStore",
                            $"SaveRecordingFiles could not resolve vessel snapshot path " +
                            $"{FormatSidecarContext(rec)} fileKind=vessel");
                    return false;
                }
                // Bug #278 follow-up (PR #177, defense-in-depth): do NOT delete an
                // existing _vessel.craft when in-memory VesselSnapshot is null. PR
                // #176's #278 fix routes FinalizePendingLimboTreeForRevert through
                // FinalizeIndividualRecording per leaf, which still hits the
                // defensive null at ParsekFlight.cs:5810 ("rec.VesselSnapshot = null"
                // when the vessel pid lookup fails) for vessel-gone debris. The
                // auto-unreserve-crew pass at ParsekScenario.cs:1131-1140 also nulls
                // the snapshot after the spawn window closes. Both leave the recording
                // with a transient in-memory null while the on-disk sidecar (written
                // earlier by PersistFinalizedRecording from PR #167's #280 fix) is
                // intact. The previous behavior — destructively delete the sidecar —
                // would race with these null-out sites and destroy persisted data on
                // the next OnSave. Stale-cleanup is the responsibility of explicit
                // recording-deletion paths (DeleteRecordingFiles), not of every save.

                // Save _ghost.craft only when it carries data distinct from _vessel.craft.
                string ghostPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
                return SaveRecordingFilesToPathsInternal(rec, precPath, vesselPath, ghostPath, incrementEpoch);
            }
            catch (Exception ex)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("RecordingStore",
                        $"SaveRecordingFiles failed before staging {FormatSidecarContext(rec)} " +
                        $"ex={FormatExceptionForSidecarLog(ex)}");
                return false;
            }
        }

        internal static void ClearSidecarLoadFailure(Recording rec)
        {
            if (rec == null)
                return;

            rec.SidecarLoadFailed = false;
            rec.SidecarLoadFailureReason = null;
            rec.SidecarUnreadableKept = false;
            rec.SidecarUnreadableKeptPayloadSize = 0;
            rec.SidecarUnreadableKeptCommittedCopy = null;
            rec.LoadedTrajectorySchemaGeneration = 0;
            rec.LoadedTrajectoryMagicTag = null;
            rec.LoadedTrajectorySchemaCompatible = false;
            rec.LoadedTrajectorySchemaFailureReason = null;
        }

        internal static void MarkSidecarLoadFailure(Recording rec, string reason)
        {
            if (rec == null)
                return;

            rec.SidecarLoadFailed = true;
            rec.SidecarLoadFailureReason = reason;
        }

        internal static bool LoadRecordingFiles(Recording rec)
        {
            if (rec == null)
            {
                RecordingStore.Log("[Parsek] WARNING: LoadRecordingFiles called with null recording");
                return false;
            }
            if (!RecordingPaths.ValidateRecordingId(rec.RecordingId))
            {
                RecordingStore.Log($"[Parsek] WARNING: LoadRecordingFiles rejected invalid recording id '{rec.RecordingId}'");
                return false;
            }

            // A file another program holds for a moment is read again within the load's shared
            // wait budget (SidecarLockRetry). Some readers turn the refused open into an
            // "invalid" or unresolved result, so the hold is confirmed on the files themselves.
            int lockWaitedMs = 0;
            for (int attempt = 1; ; attempt++)
            {
                bool ok = LoadRecordingFilesOnce(
                    rec, out string precPath, out string vesselPath, out string ghostPath, out bool sawSharingViolation);
                if (ok)
                {
                    if (attempt > 1 && !RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Info("RecordingStore",
                            $"LoadRecordingFiles: sidecar was held by another program; read on attempt " +
                            $"{attempt.ToString(CultureInfo.InvariantCulture)} {FormatSidecarContext(rec)}");
                    }
                    return true;
                }
                if (!IsUnreadableSidecarFailureReason(rec.SidecarLoadFailureReason)
                    || !(sawSharingViolation
                        || SidecarLockRetry.IsHeldByAnotherProgram(precPath)
                        || SidecarLockRetry.IsHeldByAnotherProgram(vesselPath)
                        || SidecarLockRetry.IsHeldByAnotherProgram(ghostPath)))
                {
                    return false;
                }
                if (!SidecarLockRetry.TryWait(ref lockWaitedMs))
                {
                    if (!RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Warn("RecordingStore",
                            $"LoadRecordingFiles: sidecar still held by another program at the wait cap " +
                            $"{FormatSidecarContext(rec)} reason={rec.SidecarLoadFailureReason} " +
                            $"attempts={attempt.ToString(CultureInfo.InvariantCulture)} " +
                            $"capMs={SidecarLockRetry.BudgetMs.ToString(CultureInfo.InvariantCulture)}");
                    }
                    return false;
                }
            }
        }

        /// <summary>
        /// Pure: a hydration failure that is a problem with the file itself (a read exception,
        /// bytes the reader rejects, among them a file that does not even start with the
        /// trajectory magic, which is what a zero-filled or torn head reads as; a named hash no
        /// file on disk holds; a snapshot that does not decode), as opposed to a missing
        /// trajectory, an id that names another recording, or a schema or format version
        /// mismatch. A wait may cure one of these when another program held the file, and an
        /// active or pending tree restore keeps such a recording rather than dropping it.
        /// </summary>
        internal static bool IsUnreadableSidecarFailureReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return false;
            return reason.StartsWith("exception:", StringComparison.Ordinal)
                || string.Equals(reason, "trajectory-invalid", StringComparison.Ordinal)
                || string.Equals(reason, "magic-mismatch", StringComparison.Ordinal)
                || string.Equals(reason, "stale-sidecar-epoch", StringComparison.Ordinal)
                || string.Equals(reason, "snapshot-vessel-invalid", StringComparison.Ordinal)
                || string.Equals(reason, "snapshot-ghost-invalid", StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: the size of a recording's recorded payload (points, orbit segments, track
        /// sections and their frames and checkpoints, part, flag and segment events), compared
        /// with the size at the keep (<see cref="Recording.SidecarUnreadableKeptPayloadSize"/>) to
        /// tell whether flight data was recorded into a recording kept with unreadable files.
        /// </summary>
        internal static int PayloadSizeForUnreadableKeep(Recording rec)
        {
            if (rec == null)
                return 0;
            int size = (rec.Points?.Count ?? 0)
                + (rec.OrbitSegments?.Count ?? 0)
                + (rec.PartEvents?.Count ?? 0)
                + (rec.FlagEvents?.Count ?? 0)
                + (rec.SegmentEvents?.Count ?? 0);
            if (rec.TrackSections != null)
            {
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection section = rec.TrackSections[i];
                    size += 1 + (section.frames?.Count ?? 0) + (section.checkpoints?.Count ?? 0)
                        + (section.bodyFixedFrames?.Count ?? 0);
                }
            }
            return size;
        }

        /// <summary>What a second read of an unreadable kept recording's files found.</summary>
        internal enum UnreadableKeepOutcome
        {
            /// <summary>The trajectory read and is in memory again; the mark is cleared.</summary>
            Read,
            /// <summary>Another program still holds a file, or a loss was not to be settled: nothing changed.</summary>
            Held,
            /// <summary>No file holds the named trajectory in a readable form: nothing changed.</summary>
            Gone,
        }

        /// <summary>
        /// Reads the bytes a kept recording's save named once more (the head, or the retained
        /// version holding the named hash), with the save's or the load's lock wait. Read: what the
        /// files hold goes under what memory gathered since the keep (a trajectory keep's memory
        /// holds only that; a snapshot keep's memory takes the snapshot it lacks) and the mark is
        /// cleared. A snapshot that stays unreadable while the trajectory reads is a loss: with
        /// <paramref name="settleLosses"/> its file is retired (kept as a retained version, no
        /// longer named, so no later load fails on it) and <paramref name="snapshotLost"/> is true;
        /// without it nothing changes. Never clears the mark on Held or Gone.
        /// </summary>
        internal static UnreadableKeepOutcome ReadUnreadableKeepAgain(
            Recording rec, string precPath, string vesselPath, string ghostPath, bool settleLosses,
            out string reasonNow, out int itemsFromFiles, out bool snapshotLost)
        {
            reasonNow = null;
            itemsFromFiles = 0;
            snapshotLost = false;
            var scratch = new Recording
            {
                RecordingId = rec.RecordingId,
                TreeId = rec.TreeId,
                VesselName = rec.VesselName,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = rec.SidecarEpoch,
                PrecHash = rec.PrecHash,
                VesselSnapshotHash = rec.VesselSnapshotHash,
                GhostSnapshotHash = rec.GhostSnapshotHash,
                GhostSnapshotMode = rec.GhostSnapshotMode,
            };

            bool read;
            bool blocked;
            int lockWaitedMs = 0;
            while (true)
            {
                // Resolved per attempt: a held head cannot be hashed, so only the attempt after the
                // hold can tell whether the head or a retained version holds the named bytes.
                string readPrec = NamedReadPath(precPath, rec.RecordingId, SidecarKind.Prec, rec.PrecHash);
                string readVessel = NamedReadPath(vesselPath, rec.RecordingId, SidecarKind.Vessel, rec.VesselSnapshotHash);
                string readGhost = NamedReadPath(ghostPath, rec.RecordingId, SidecarKind.Ghost, rec.GhostSnapshotHash);
                ClearSidecarLoadFailure(scratch);
                bool sawSharingViolation = false;
                try
                {
                    read = LoadRecordingFilesFromPathsInternal(scratch, readPrec, readVessel, readGhost);
                }
                catch (Exception ex)
                {
                    sawSharingViolation = ex is IOException io && FileIOUtils.IsSharingViolation(io);
                    MarkSidecarLoadFailure(scratch, "exception:" + ex.GetType().Name);
                    read = false;
                }
                blocked = false;
                if (read)
                    break;
                bool fileProblem = IsUnreadableSidecarFailureReason(scratch.SidecarLoadFailureReason);
                bool held = fileProblem
                    && (sawSharingViolation
                        || SidecarLockRetry.IsHeldByAnotherProgram(readPrec)
                        || SidecarLockRetry.IsHeldByAnotherProgram(readVessel)
                        || SidecarLockRetry.IsHeldByAnotherProgram(readGhost));
                blocked = held
                    || (fileProblem
                        && (SidecarLockRetry.ExistsButCannotBeOpened(readPrec)
                            || SidecarLockRetry.ExistsButCannotBeOpened(readVessel)
                            || SidecarLockRetry.ExistsButCannotBeOpened(readGhost)));
                if (!held || !SidecarLockRetry.TryWait(ref lockWaitedMs))
                    break;
            }

            reasonNow = scratch.SidecarLoadFailureReason;
            if (blocked)
                return UnreadableKeepOutcome.Held;
            // The snapshots are read after the whole trajectory, so a snapshot failure means the
            // trajectory in the scratch recording is complete.
            bool snapshotUnreadable = !read && reasonNow != null
                && reasonNow.StartsWith("snapshot-", StringComparison.Ordinal);
            if (!read && !snapshotUnreadable)
                return UnreadableKeepOutcome.Gone;
            if (snapshotUnreadable && !settleLosses)
                return UnreadableKeepOutcome.Held;

            if (!IsSnapshotKeep(rec))
            {
                // Memory holds only what was recorded since the keep. Whatever the files hold
                // from where that starts on (a predicted ending a takeover would have dropped,
                // a tail a quickload would have cut) is cut first, as the session would have
                // cut it had the files been in memory.
                itemsFromFiles = PutTrajectoryUnder(rec, scratch);
            }
            TakeSnapshotsOrRetire(rec, scratch, vesselPath, ghostPath, retireUnreadable: snapshotUnreadable);
            if (snapshotUnreadable)
            {
                snapshotLost = true;
                rec.MarkFilesDirty();
            }
            ClearSidecarLoadFailure(rec);
            return UnreadableKeepOutcome.Read;
        }

        /// <summary>
        /// Puts the trajectory of <paramref name="earlier"/> (cut where <paramref name="rec"/>'s own
        /// data starts, so it is changed) in front of what <paramref name="rec"/> holds. Returns the
        /// number of items put there.
        /// </summary>
        private static int PutTrajectoryUnder(Recording rec, Recording earlier)
        {
            double memoryStartUT = EarliestPayloadUT(rec);
            if (!double.IsNaN(memoryStartUT))
            {
                ParsekScenario.TrimRecordingPastUT(earlier, memoryStartUT);
                earlier.Points.RemoveAll(p => p.ut >= memoryStartUT);
            }
            rec.Points.InsertRange(0, earlier.Points);
            rec.OrbitSegments.InsertRange(0, earlier.OrbitSegments);
            rec.TrackSections.InsertRange(0, earlier.TrackSections);
            rec.PartEvents.InsertRange(0, earlier.PartEvents);
            rec.FlagEvents.InsertRange(0, earlier.FlagEvents);
            rec.SegmentEvents.InsertRange(0, earlier.SegmentEvents);
            return PayloadSizeForUnreadableKeep(earlier);
        }

        /// <summary>
        /// The committed recording <paramref name="rec"/> is a copy of (a committed flight resumed
        /// in place), when it holds its trajectory; else null. One that itself waits for its files
        /// reads them again first. After the merge the committed row is <paramref name="rec"/>
        /// itself, so the copy the commit set aside answers
        /// (<see cref="Recording.SidecarUnreadableKeptCommittedCopy"/>).
        /// </summary>
        internal static Recording FindWholeCommittedCopy(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || string.IsNullOrEmpty(rec.TreeId))
                return null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i]?.Recordings == null
                    || !string.Equals(trees[i].Id, rec.TreeId, StringComparison.Ordinal)
                    || !trees[i].Recordings.TryGetValue(rec.RecordingId, out Recording copy)
                    || copy == null || ReferenceEquals(copy, rec))
                    continue;
                Recording whole = WholeCopyOf(copy);
                if (whole != null)
                    return whole;
            }
            return rec.SidecarUnreadableKeptCommittedCopy != null
                ? WholeCopyOf(rec.SidecarUnreadableKeptCommittedCopy)
                : null;
        }

        /// <summary>
        /// The commit is about to replace <paramref name="committedCopy"/> with
        /// <paramref name="rec"/>, whose files are still held: a copy of it is set aside on
        /// <paramref name="rec"/> for the save that finds those files damaged.
        /// </summary>
        internal static void SetCommittedCopyAside(Recording rec, Recording committedCopy)
        {
            rec.SidecarUnreadableKeptCommittedCopy =
                Recording.DeepClone(WholeCopyOf(committedCopy) ?? committedCopy);
        }

        /// <summary>
        /// <paramref name="copy"/> when it holds its trajectory. A row that an earlier merge
        /// committed while its files were held holds only what was flown for that merge: then a new
        /// copy with the data that merge set aside under it. Null when neither is whole.
        /// </summary>
        private static Recording WholeCopyOf(Recording copy)
        {
            if (HoldsItsTrajectory(copy))
                return copy;
            Recording earlier = copy.SidecarUnreadableKeptCommittedCopy;
            if (earlier == null || !HoldsItsTrajectory(earlier))
                return null;
            Recording joined = Recording.DeepClone(copy);
            TakeCommittedDataUnder(joined, earlier, null, null);
            ClearSidecarLoadFailure(joined);
            return joined;
        }

        /// <summary>
        /// Puts the trajectory of <paramref name="committedCopy"/> under what <paramref name="rec"/>
        /// holds, and gives it the snapshots it lacks. Each part taken brings its hash: the bytes
        /// <paramref name="rec"/> named are gone, so until its next write lands a save has to name
        /// the committed ones.
        /// </summary>
        private static void TakeCommittedDataUnder(
            Recording rec, Recording committedCopy, string vesselPath, string ghostPath)
        {
            Recording data = Recording.DeepClone(committedCopy);
            PutTrajectoryUnder(rec, data);
            rec.PrecHash = committedCopy.PrecHash;
            bool lacksVessel = rec.VesselSnapshot == null;
            bool lacksGhost = rec.GhostVisualSnapshot == null;
            TakeSnapshotsOrRetire(rec, data, vesselPath, ghostPath, retireUnreadable: false);
            if (lacksVessel && rec.VesselSnapshot != null)
                rec.VesselSnapshotHash = committedCopy.VesselSnapshotHash;
            if (lacksGhost && rec.GhostVisualSnapshot != null)
                rec.GhostSnapshotHash = committedCopy.GhostSnapshotHash;
        }

        /// <summary>
        /// True when what <paramref name="rec"/> recorded before the keep is only in its files:
        /// memory holds nothing but what was recorded since.
        /// </summary>
        internal static bool TrajectoryIsOnlyInItsFiles(Recording rec)
        {
            return rec != null && rec.SidecarUnreadableKept && !IsSnapshotKeep(rec);
        }

        private static bool IsSnapshotKeep(Recording rec)
        {
            return rec.SidecarLoadFailureReason != null
                && rec.SidecarLoadFailureReason.StartsWith("snapshot-", StringComparison.Ordinal);
        }

        private static bool HoldsItsTrajectory(Recording copy)
        {
            if (copy.SidecarUnreadableKept)
                ReadUnreadableKeepAgain(copy, settleLosses: false, out _, out _);
            return !copy.SidecarLoadFailed && !double.IsNaN(EarliestPayloadUT(copy));
        }

        /// <summary><see cref="ReadUnreadableKeepAgain(Recording, string, string, string, bool, out string, out int, out bool)"/>
        /// over the recording's own files in the current save.</summary>
        internal static UnreadableKeepOutcome ReadUnreadableKeepAgain(
            Recording rec, bool settleLosses, out string reasonNow, out bool snapshotLost)
        {
            return ReadUnreadableKeepAgain(rec,
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId)),
                settleLosses, out reasonNow, out _, out snapshotLost);
        }

        /// <summary>
        /// A kept recording whose named trajectory is gone is about to be written with what memory
        /// holds. When it continues a committed recording that is whole, that one's trajectory goes
        /// under the new data, because the merge replaces the committed row with this one. It takes
        /// the snapshots its files still hold (else the committed ones), and a snapshot that does
        /// not decode is retired, so no later load fails on it. Then the mark is cleared. Returns
        /// true when a committed copy gave its data.
        /// </summary>
        internal static bool GiveUpLostTrajectoryOfUnreadableKeep(Recording rec, string vesselPath, string ghostPath)
        {
            Recording committedCopy = FindWholeCommittedCopy(rec);
            rec.PrecHash = null;
            var scratch = new Recording { RecordingId = rec.RecordingId, GhostSnapshotMode = rec.GhostSnapshotMode };
            try
            {
                LoadSnapshotSidecarsFromPaths(scratch,
                    NamedReadPath(vesselPath, rec.RecordingId, SidecarKind.Vessel, rec.VesselSnapshotHash),
                    NamedReadPath(ghostPath, rec.RecordingId, SidecarKind.Ghost, rec.GhostSnapshotHash));
                TakeSnapshotsOrRetire(rec, scratch, vesselPath, ghostPath, retireUnreadable: true);
            }
            catch (Exception ex)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("RecordingStore",
                        $"Snapshots of kept recording {rec.RecordingId} not read: ex={FormatExceptionForSidecarLog(ex)}");
            }
            if (committedCopy != null)
                TakeCommittedDataUnder(rec, committedCopy, vesselPath, ghostPath);
            ClearSidecarLoadFailure(rec);
            rec.MarkFilesDirty();
            return committedCopy != null;
        }

        private static void TakeSnapshotsOrRetire(
            Recording rec, Recording scratch, string vesselPath, string ghostPath, bool retireUnreadable)
        {
            if (rec.VesselSnapshot == null && scratch.VesselSnapshot != null)
                rec.VesselSnapshot = scratch.VesselSnapshot;
            if (rec.GhostVisualSnapshot == null && scratch.GhostVisualSnapshot != null)
            {
                rec.GhostVisualSnapshot = scratch.GhostVisualSnapshot;
                rec.GhostSnapshotMode = scratch.GhostSnapshotMode;
            }
            if (!retireUnreadable)
                return;
            if (rec.VesselSnapshot == null && RetireUnreadableSnapshot(rec, vesselPath, SidecarKind.Vessel))
                rec.VesselSnapshotHash = null;
            if (rec.GhostVisualSnapshot == null && RetireUnreadableSnapshot(rec, ghostPath, SidecarKind.Ghost))
                rec.GhostSnapshotHash = null;
        }

        /// <summary><see cref="GiveUpLostTrajectoryOfUnreadableKeep(Recording, string, string)"/> over
        /// the recording's own files in the current save.</summary>
        internal static bool GiveUpLostTrajectoryOfUnreadableKeep(Recording rec)
        {
            return GiveUpLostTrajectoryOfUnreadableKeep(rec,
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId)));
        }

        /// <summary>
        /// Takes an unreadable snapshot head off its name, kept as a retained version, so the
        /// recording's next save can stop naming it: a named snapshot that does not decode sets a
        /// committed tree aside on every cold load. False (and still named) when the file could not
        /// be moved.
        /// </summary>
        private static bool RetireUnreadableSnapshot(Recording rec, string path, SidecarKind kind)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return true;
            try
            {
                SidecarFileCommitBatch.Apply(new List<SidecarFileCommitBatch.StagedChange>
                {
                    SidecarFileCommitBatch.RetainedDelete(path, rec.RecordingId, kind),
                }, () => RecordingStore.SuppressLogging);
                return true;
            }
            catch (Exception ex)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("RecordingStore",
                        $"Unreadable snapshot not retired: rec={rec.RecordingId} kind={SidecarVersions.Label(kind)} " +
                        $"path='{FormatPathForSidecarLog(path)}' ex={FormatExceptionForSidecarLog(ex)}");
                return false;
            }
        }

        /// <summary>
        /// Before the first write of a recording kept with unreadable files into which something
        /// was recorded since (<see cref="Recording.SidecarUnreadableKept"/>), reads its files
        /// again (<see cref="ReadUnreadableKeepAgain"/>). Returns true when the write may go
        /// ahead: they read and are joined, or the named bytes are gone and the write saves what
        /// memory holds (the unreadable head is kept as a retained version by the write). Returns
        /// false to skip it while a file cannot be opened; the next write tries again.
        /// </summary>
        internal static bool ResolveUnreadableKeepBeforeWrite(
            Recording rec, int payload, string precPath, string vesselPath, string ghostPath)
        {
            string reason = rec.SidecarLoadFailureReason;
            int recordedSince = payload - rec.SidecarUnreadableKeptPayloadSize;
            UnreadableKeepOutcome outcome = ReadUnreadableKeepAgain(
                rec, precPath, vesselPath, ghostPath, settleLosses: true,
                out string reasonNow, out int fromFiles, out bool snapshotLost);
            if (outcome == UnreadableKeepOutcome.Read)
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles: recording {rec.RecordingId} kept although its files could not be read " +
                        $"(reason='{reason ?? "<none>"}') was recorded into since; its files read now and their " +
                        $"{fromFiles.ToString(CultureInfo.InvariantCulture)} item(s) go under the " +
                        $"{recordedSince.ToString(CultureInfo.InvariantCulture)} " +
                        $"recorded since (snapshotLost={snapshotLost})");
                }
                return true;
            }

            if (outcome == UnreadableKeepOutcome.Held)
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.WarnRateLimited("RecordingStore", "unreadable-kept-held|" + rec.RecordingId,
                        $"SaveRecordingFiles: recording {rec.RecordingId} kept although its files could not be read " +
                        "was recorded into since, but its files are still held by another program: not written, " +
                        "the next write tries again");
                }
                return false;
            }

            bool fromCommittedCopy = GiveUpLostTrajectoryOfUnreadableKeep(rec, vesselPath, ghostPath);
            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("RecordingStore",
                    $"SaveRecordingFiles: recording {rec.RecordingId} kept although its files could not be read " +
                    $"(reason='{reason ?? "<none>"}') was recorded into since, and no file holds the bytes its save " +
                    $"named in a readable form (now '{reasonNow ?? "<none>"}'): writing what " +
                    $"memory holds (committedCopyUnderIt={fromCommittedCopy}); the unreadable file is kept as a retained version");
            }
            return true;
        }

        /// <summary>
        /// Pure: the earliest UT any recorded item of <paramref name="rec"/> holds (points, orbit
        /// segment and track section starts, part, flag and segment events), or NaN when it
        /// holds none.
        /// </summary>
        internal static double EarliestPayloadUT(Recording rec)
        {
            double earliest = double.NaN;
            void Take(double ut)
            {
                if (!double.IsNaN(ut) && !double.IsInfinity(ut) && (double.IsNaN(earliest) || ut < earliest))
                    earliest = ut;
            }
            if (rec == null)
                return earliest;
            if (rec.Points != null) for (int i = 0; i < rec.Points.Count; i++) Take(rec.Points[i].ut);
            if (rec.OrbitSegments != null) for (int i = 0; i < rec.OrbitSegments.Count; i++) Take(rec.OrbitSegments[i].startUT);
            if (rec.TrackSections != null) for (int i = 0; i < rec.TrackSections.Count; i++) Take(rec.TrackSections[i].startUT);
            if (rec.PartEvents != null) for (int i = 0; i < rec.PartEvents.Count; i++) Take(rec.PartEvents[i].ut);
            if (rec.FlagEvents != null) for (int i = 0; i < rec.FlagEvents.Count; i++) Take(rec.FlagEvents[i].ut);
            if (rec.SegmentEvents != null) for (int i = 0; i < rec.SegmentEvents.Count; i++) Take(rec.SegmentEvents[i].ut);
            return earliest;
        }

        /// <summary>
        /// The path that holds the bytes <paramref name="namedHash"/> names: the head when it
        /// holds them (or no hash is named), else the retained version, else the head.
        /// </summary>
        private static string NamedReadPath(string headPath, string recordingId, SidecarKind kind, string namedHash)
        {
            if (string.IsNullOrEmpty(headPath) || string.IsNullOrEmpty(namedHash))
                return headPath;
            SidecarResolution r = SidecarVersionResolution.Resolve(headPath, recordingId, kind, namedHash);
            return r.Source == SidecarResolveSource.Unresolved ? headPath : r.ReadPath;
        }

        private static bool LoadRecordingFilesOnce(
            Recording rec, out string precPath, out string vesselPath, out string ghostPath,
            out bool sawSharingViolation)
        {
            ClearSidecarLoadFailure(rec);
            precPath = null;
            vesselPath = null;
            ghostPath = null;
            sawSharingViolation = false;
            try
            {
                precPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
                vesselPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
                ghostPath = RecordingPaths.ResolveSaveScopedPath(
                    RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
                return LoadRecordingFilesFromPathsInternal(rec, precPath, vesselPath, ghostPath);
            }
            catch (Exception ex)
            {
                sawSharingViolation = ex is IOException io && FileIOUtils.IsSharingViolation(io);
                MarkSidecarLoadFailure(rec, "exception:" + ex.GetType().Name);
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles failed {FormatSidecarContext(rec)} fileKind=trajectory+snapshots " +
                        $"trajectoryPath='{FormatPathForSidecarLog(precPath)}' " +
                        $"vesselPath='{FormatPathForSidecarLog(vesselPath)}' " +
                        $"ghostPath='{FormatPathForSidecarLog(ghostPath)}' " +
                        $"ex={FormatExceptionForSidecarLog(ex)}");
                }
                return false;
            }
        }

        /// <summary>
        /// Bug #270: Returns true if the sidecar file's epoch doesn't match the
        /// recording's expected epoch (loaded from .sfs). When true, the caller
        /// should skip trajectory deserialization — the .prec is from a different
        /// save point and its data would be inconsistent with the .sfs metadata.
        /// </summary>
        internal static bool ShouldSkipStaleSidecar(Recording rec, int fileEpoch)
        {
            if (fileEpoch == rec.SidecarEpoch)
                return false;  // epochs match — sidecar is valid

            ParsekLog.Warn("RecordingStore",
                $"Sidecar epoch mismatch {FormatSidecarContext(rec)}: " +
                $".sfs expects epoch {rec.SidecarEpoch}, .prec has epoch {fileEpoch} — " +
                $"sidecar is stale (bug #270), skipping sidecar load (trajectory + snapshots)");
            return true;
        }

        internal static bool LoadRecordingFilesFromPathsForTesting(
            Recording rec, string precPath, string vesselPath, string ghostPath)
        {
            if (rec == null)
                throw new ArgumentNullException(nameof(rec));

            ClearSidecarLoadFailure(rec);
            return LoadRecordingFilesFromPathsInternal(rec, precPath, vesselPath, ghostPath);
        }

        private static bool LoadRecordingFilesFromPathsInternal(
            Recording rec, string precPath, string vesselPath, string ghostPath)
        {
            // A hash is never laundered (design-load-restores-the-save.md 4.4): a recording
            // whose hydration fails keeps the hashes its save named, so the next save names
            // the same bytes again and a later load can still find them.
            string namedPrecHash = rec.PrecHash;
            string namedVesselHash = rec.VesselSnapshotHash;
            string namedGhostHash = rec.GhostSnapshotHash;
            bool ok = LoadRecordingFilesResolved(
                rec, precPath, vesselPath, ghostPath, SidecarVersionResolution.IsActive);
            if (!ok)
            {
                rec.PrecHash = namedPrecHash;
                rec.VesselSnapshotHash = namedVesselHash;
                rec.GhostSnapshotHash = namedGhostHash;
            }
            return ok;
        }

        /// <summary>
        /// Cold-load version resolution for the three hashed sidecars (design 4.4 steps 1-4).
        /// Rewrites the three read paths in place; promotes version-sourced sidecars to head
        /// when exactly one node of the loaded save names the recording. Returns a failure
        /// reason when a named hash cannot be found (null otherwise).
        /// </summary>
        private static string ResolveSidecarPathsForColdLoad(
            Recording rec,
            ref string precPath, ref string vesselPath, ref string ghostPath,
            out SidecarResolution precResolution)
        {
            string id = rec.RecordingId;
            precResolution = SidecarVersionResolution.Resolve(precPath, id, SidecarKind.Prec, rec.PrecHash);
            SidecarResolution vesselResolution =
                SidecarVersionResolution.Resolve(vesselPath, id, SidecarKind.Vessel, rec.VesselSnapshotHash);
            SidecarResolution ghostResolution =
                SidecarVersionResolution.Resolve(ghostPath, id, SidecarKind.Ghost, rec.GhostSnapshotHash);
            var all = new[] { precResolution, vesselResolution, ghostResolution };

            var versions = new List<SidecarResolution>(3);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Source == SidecarResolveSource.Version)
                    versions.Add(all[i]);
            }

            if (versions.Count > 0)
            {
                int owners = SidecarVersionResolution.OwnerCount(id);
                string notPromotedReason = null;
                if (owners != 1)
                {
                    notPromotedReason = "multiple-owners";
                }
                else if (!SidecarVersionResolution.TryPromote(id, versions, out string promoteFailure))
                {
                    notPromotedReason = "promote-failed";
                    ParsekLog.Warn("RecordingStore",
                        $"Sidecar version promote failed rec={id} ex={promoteFailure}");
                }

                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Source != SidecarResolveSource.Version)
                        continue;
                    if (notPromotedReason == null)
                    {
                        all[i].Promoted = true;
                    }
                    else
                    {
                        ParsekLog.Info("RecordingStore",
                            $"Sidecar version read without promote: rec={id} " +
                            $"kind={SidecarVersions.Label(all[i].Kind)} hash={all[i].NamedHash} " +
                            $"reason={notPromotedReason} owners={owners}");
                    }
                }
            }

            precResolution = all[0];
            for (int i = 0; i < all.Length; i++)
                SidecarVersionResolution.NoteResolved(rec, all[i]);

            precPath = all[0].ReadPath;
            vesselPath = all[1].ReadPath;
            ghostPath = all[2].ReadPath;

            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Source != SidecarResolveSource.Unresolved)
                    continue;
                bool isPrec = all[i].Kind == SidecarKind.Prec;
                // A missing snapshot head is today's "missing snapshot" (not a failure); a
                // missing trajectory or any head holding other bytes is today's stale or
                // missing sidecar, with the hash in the log.
                if (!isPrec && !all[i].HeadExists)
                    continue;
                string reason = all[i].HeadExists ? "stale-sidecar-epoch" : "trajectory-missing";
                ParsekLog.Warn("RecordingStore",
                    $"Sidecar version unresolved: rec={id} kind={SidecarVersions.Label(all[i].Kind)} " +
                    $"hash={all[i].NamedHash} headExists={all[i].HeadExists} reason={reason} " +
                    "- neither the head nor a retained version holds the bytes the save names");
                return reason;
            }
            return null;
        }

        private static bool LoadRecordingFilesResolved(
            Recording rec, string precPath, string vesselPath, string ghostPath, bool resolveVersions)
        {
            SidecarResolution precResolution = default(SidecarResolution);
            string precHead = precPath, vesselHead = vesselPath, ghostHead = ghostPath;
            if (resolveVersions)
            {
                rec.SidecarVersionsResolved = true;
                string unresolvedReason = ResolveSidecarPathsForColdLoad(
                    rec, ref precPath, ref vesselPath, ref ghostPath, out precResolution);
                if (unresolvedReason != null)
                {
                    MarkSidecarLoadFailure(rec, unresolvedReason);
                    return false;
                }
            }
            bool precHashResolved = resolveVersions
                && (precResolution.Source == SidecarResolveSource.Head
                    || precResolution.Source == SidecarResolveSource.Version);
            bool precReadFromVersion = resolveVersions
                && precResolution.Source == SidecarResolveSource.Version;
            // Read before the files are, like the save gate's own stamp.
            bool readsHeads = string.Equals(precPath, precHead, StringComparison.Ordinal)
                && string.Equals(vesselPath, vesselHead, StringComparison.Ordinal)
                && string.Equals(ghostPath, ghostHead, StringComparison.Ordinal);
            var statesBeforeRead = new SidecarVerifiedStamps.Stamp
            {
                PrecPath = precPath, VesselPath = vesselPath, GhostPath = ghostPath,
            };
            if (readsHeads)
                statesBeforeRead.ReadFileStates();

            // Load .prec trajectory file
            // ConfigNode.Save writes the node's contents (values + children),
            // and ConfigNode.Load returns a node containing those contents directly.
            if (string.IsNullOrEmpty(precPath) || !File.Exists(precPath))
            {
                MarkSidecarLoadFailure(rec, "trajectory-missing");
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: missing trajectory sidecar {FormatSidecarContext(rec)} " +
                        $"fileKind=trajectory path='{FormatPathForSidecarLog(precPath)}'");
                }
                return false;
            }

            TrajectorySidecarProbe probe;
            if (!TryProbeTrajectorySidecar(precPath, out probe))
            {
                MarkSidecarLoadFailure(rec, "trajectory-invalid");
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: invalid trajectory sidecar {FormatSidecarContext(rec)} " +
                        $"fileKind=trajectory path='{FormatPathForSidecarLog(precPath)}'");
                }
                return false;
            }
            if (!probe.Supported)
            {
                string reason = string.IsNullOrEmpty(probe.FailureReason)
                    ? "trajectory-unsupported"
                    : probe.FailureReason;
                rec.LoadedTrajectorySchemaGeneration = probe.SchemaGeneration;
                rec.LoadedTrajectoryMagicTag = probe.MagicTag;
                rec.LoadedTrajectorySchemaCompatible = false;
                rec.LoadedTrajectorySchemaFailureReason = reason;
                MarkSidecarLoadFailure(rec, reason);
                ParsekLog.Warn("RecordingStore",
                    $"LoadRecordingFiles: unsupported trajectory sidecar schema {FormatSidecarContext(rec)} " +
                    $"fileKind=trajectory path='{FormatPathForSidecarLog(precPath)}' " +
                    $"encoding={probe.Encoding} magic={probe.MagicTag ?? "<none>"} " +
                    $"version={probe.FormatVersion} generation={probe.SchemaGeneration} " +
                    $"reason={reason} action=skip");
                return false;
            }

            rec.LoadedTrajectorySchemaGeneration = probe.SchemaGeneration;
            rec.LoadedTrajectoryMagicTag = probe.MagicTag;
            rec.LoadedTrajectorySchemaCompatible = true;
            rec.LoadedTrajectorySchemaFailureReason = null;

            if (!RecordingStore.IsRecordingSchemaCompatible(
                    rec.RecordingFormatVersion,
                    rec.RecordingSchemaGeneration,
                    out string metadataSchemaReason)
                || !SidecarStampsAgreeWithMetadata(
                    probe.FormatVersion, probe.SchemaGeneration,
                    rec.RecordingFormatVersion, rec.RecordingSchemaGeneration))
            {
                string reason = metadataSchemaReason
                    ?? (probe.SchemaGeneration != rec.RecordingSchemaGeneration
                        ? "generation-mismatch"
                        : "format-version-mismatch");
                rec.LoadedTrajectorySchemaCompatible = false;
                rec.LoadedTrajectorySchemaFailureReason = reason;
                MarkSidecarLoadFailure(rec, reason);
                ParsekLog.Warn("RecordingStore",
                    $"LoadRecordingFiles: recording metadata/trajectory schema mismatch {FormatSidecarContext(rec)} " +
                    $"fileKind=trajectory path='{FormatPathForSidecarLog(precPath)}' " +
                    $"metadataVersion={rec.RecordingFormatVersion} metadataGeneration={rec.RecordingSchemaGeneration} " +
                    $"sidecarVersion={probe.FormatVersion} sidecarGeneration={probe.SchemaGeneration} " +
                    $"magic={probe.MagicTag ?? "<none>"} reason={reason} action=skip");
                return false;
            }

            // Validate recordingId inside file matches
            string fileId = probe.RecordingId;
            if (fileId != null && fileId != rec.RecordingId)
            {
                MarkSidecarLoadFailure(rec, "trajectory-id-mismatch");
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: trajectory recording id mismatch {FormatSidecarContext(rec)} " +
                        $"fileKind=trajectory path='{FormatPathForSidecarLog(precPath)}' fileId='{fileId}'");
                }
                return false;
            }

            // Bug #270: validate sidecar epoch. On a Cold load a named hash that resolved
            // replaces the epoch comparison: it is the stronger proof, and it also catches a
            // same-epoch rewrite the epoch rule accepts.
            if (!precHashResolved && ShouldSkipStaleSidecar(rec, probe.SidecarEpoch))
            {
                MarkSidecarLoadFailure(rec, "stale-sidecar-epoch");
                return false;
            }

            // The probe and the full read open the same resolved path; hash the file the
            // full read consumes (single-threaded, nothing writes it in between).
            string precReadHash = precHashResolved ? rec.PrecHash : SidecarContentHash.ComputeFile(precPath);
            DeserializeTrajectorySidecar(precPath, probe, rec);

            // Phase 1 smoothing pipeline (design doc §17.3.1, §18 row 1).
            // Hydrate / lazily fit Catmull-Rom splines for every eligible
            // ABSOLUTE-frame ExoPropulsive / ExoBallistic section. Routed
            // through SmoothingPipeline so .pann freshness is gated on the
            // five-field cache key (HR-10) and write failure stays soft
            // (HR-9 — .pann is regenerable, must not abort .prec hydration).
            string pannRelativePath = RecordingPaths.BuildAnnotationsRelativePath(rec.RecordingId);
            if (!string.IsNullOrEmpty(pannRelativePath))
            {
                string pannPath = RecordingPaths.ResolveSaveScopedPath(pannRelativePath);
                if (!string.IsNullOrEmpty(pannPath))
                {
                    // Defense-in-depth: even though TryProbe and TryRead both
                    // wrap their I/O in broad catches and return false on any
                    // malformed/locked file, an outer guard here ensures a
                    // never-anticipated exception inside SmoothingPipeline
                    // can never abort recording load (HR-9: .pann is
                    // regenerable, never blocks .prec hydration).
                    try
                    {
                        if (precReadFromVersion)
                        {
                            // The .pann is keyed by the sidecar epoch, which a retained version
                            // can share with the head: recompute from the trajectory just read.
                            ParsekLog.Verbose("RecordingStore",
                                $"Sidecar version read: annotation cache dropped: rec={rec.RecordingId} reason=version-read");
                            Parsek.Rendering.SectionAnnotationStore.RemoveRecording(rec.RecordingId);
                            Parsek.Rendering.SmoothingPipeline.PersistAfterCommit(rec, pannPath);
                        }
                        else
                        {
                            Parsek.Rendering.SmoothingPipeline.LoadOrCompute(rec, pannPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn("Pipeline-Sidecar",
                            $"LoadOrCompute threw unexpectedly for recordingId={rec.RecordingId}: " +
                            $"{ex.GetType().Name}: {ex.Message} — recording load continues without .pann annotations");
                    }
                }
            }

            // #412: Run degenerate-interval normalization as soon as trajectory points are
            // hydrated, BEFORE snapshot loading. A snapshot-sidecar failure below returns
            // early while leaving Points populated; ParsekScenario.OnLoad still commits the
            // recording, and ParsekKSC treats any enabled recording with >= 2 points as
            // playback-eligible, so waiting until after snapshot success would let a
            // degenerate LoopIntervalSeconds=0 slip past the auto-repair.
            NormalizeDegenerateLoopInterval(rec);

            // #288/#475: eagerly populate TerminalOrbit from the last endpoint-aligned
            // orbit segment when the cache is empty or obviously stale. Without this,
            // GhostMap and spawn consumers can miss or mis-frame orbital end states.
            if (ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec))
            {
                string bodyBeforePopulate = rec.TerminalOrbitBody;
                ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);
                if (!string.Equals(rec.TerminalOrbitBody, bodyBeforePopulate, StringComparison.Ordinal))
                {
                    RecordingStore.Log(string.Format(CultureInfo.InvariantCulture,
                        "[Parsek] Eager-populated TerminalOrbit for {0} from last orbit segment (body={1}, sma={2:F0})",
                        rec.RecordingId,
                        rec.TerminalOrbitBody,
                        rec.TerminalOrbitSemiMajorAxis));
                }
            }

            RecordingEndpointPhase endpointPhaseBeforeBackfill = rec.EndpointPhase;
            string endpointBodyBeforeBackfill = rec.EndpointBodyName;
            if (RecordingEndpointResolver.BackfillEndpointDecision(rec, "RecordingStore.LoadRecordingFilesFromPathsInternal")
                && (rec.EndpointPhase != endpointPhaseBeforeBackfill
                    || !string.Equals(rec.EndpointBodyName, endpointBodyBeforeBackfill, StringComparison.Ordinal)))
            {
                RecordingStore.Log($"[Parsek] Backfilled endpoint decision for {rec.RecordingId} (phase={rec.EndpointPhase}, body={rec.EndpointBodyName ?? "(none)"})");
            }

            // Load snapshot sidecars only after the trajectory probe passes the
            // recording-id and sidecar-epoch safety gates.
            SnapshotSidecarLoadSummary snapshotSummary = LoadSnapshotSidecarsFromPaths(rec, vesselPath, ghostPath);
            if (!string.IsNullOrEmpty(snapshotSummary.FailureReason))
            {
                MarkSidecarLoadFailure(rec, snapshotSummary.FailureReason);
                return false;
            }

            // Memory now holds these bytes: record their hashes. A resolved hash is already
            // the named one; a head read under the epoch rule (no hash, or a non-Cold load)
            // is hashed from the file just read.
            rec.PrecHash = precReadHash;
            rec.VesselSnapshotHash = HashOfLoadedSnapshot(
                snapshotSummary.VesselState, vesselPath, rec.VesselSnapshotHash, resolveVersions);
            rec.GhostSnapshotHash = HashOfLoadedSnapshot(
                snapshotSummary.GhostState, ghostPath, rec.GhostSnapshotHash, resolveVersions);
            if (readsHeads)
                StampFilesReadByLoad(rec, probe, snapshotSummary, statesBeforeRead, precPath, vesselPath, ghostPath);

            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Verbose("RecordingStore",
                    $"LoadRecordingFiles: id={rec.RecordingId} ghostSnapshotMode={rec.GhostSnapshotMode} " +
                    $"hasVesselSnapshot={rec.VesselSnapshot != null} hasGhostSnapshot={rec.GhostVisualSnapshot != null}");
            }

            return true;
        }

        /// <summary>
        /// Stamps the files a load just read, so the first save after it does not read them all
        /// again. The load reads more than the save gate's deep check
        /// (<see cref="AreRecordingFilesCurrentAtPaths"/>) does; the conditions here are the ones
        /// the check holds and a load lets pass: another epoch under a named hash, an older
        /// generation, a header without an id, a snapshot file the load had no use for.
        /// </summary>
        private static void StampFilesReadByLoad(
            Recording rec, TrajectorySidecarProbe probe, SnapshotSidecarLoadSummary snapshots,
            SidecarVerifiedStamps.Stamp statesBeforeRead,
            string precPath, string vesselPath, string ghostPath)
        {
            if (probe.SidecarEpoch != rec.SidecarEpoch
                || probe.SchemaGeneration != RecordingStore.CurrentRecordingSchemaGeneration
                || probe.FormatVersion != rec.RecordingFormatVersion
                || !string.Equals(probe.RecordingId, rec.RecordingId, StringComparison.Ordinal)
                || !SnapshotFileWasRead(statesBeforeRead.Vessel, snapshots.VesselState)
                || !SnapshotFileWasRead(statesBeforeRead.Ghost, snapshots.GhostState))
                return;
            SidecarVerifiedStamps.Stamp stamp = DescribeForStamp(rec, precPath, vesselPath, ghostPath);
            stamp.Prec = statesBeforeRead.Prec;
            stamp.Vessel = statesBeforeRead.Vessel;
            stamp.Ghost = statesBeforeRead.Ghost;
            if ((stamp.VesselExpected && !stamp.Vessel.Exists) || (stamp.GhostExpected && !stamp.Ghost.Exists))
                return;
            SidecarVerifiedStamps.Record(stamp);
        }

        private static bool SnapshotFileWasRead(
            SidecarVerifiedStamps.FileState state, SnapshotSidecarLoadState loaded)
        {
            return loaded == SnapshotSidecarLoadState.Loaded
                || (loaded == SnapshotSidecarLoadState.Missing && !state.Exists && state.Length == 0);
        }

        internal static string HashOfLoadedSnapshot(
            SnapshotSidecarLoadState state, string path, string currentHash, bool resolved)
        {
            if (state != SnapshotSidecarLoadState.Loaded || string.IsNullOrEmpty(path))
                return currentHash;
            if (resolved && !string.IsNullOrEmpty(currentHash))
                return currentHash;
            return SidecarContentHash.ComputeFile(path);
        }

        /// <summary>
        /// Pure: a trajectory sidecar belongs to its metadata when both name the same format (the
        /// recording's own layout, design-recorder-format-step.md 6.3: a v1 file under a v2
        /// recording, or the reverse, never agrees, because the next write would convert it) and
        /// either the same generation or a metadata generation upgraded on read (it now carries the
        /// current one) over a sidecar generation that passes the gate through the upgrade lane.
        /// </summary>
        internal static bool SidecarStampsAgreeWithMetadata(
            int sidecarFormat, int sidecarGeneration, int metadataFormat, int metadataGeneration)
        {
            if (sidecarFormat != metadataFormat)
                return false;
            if (sidecarGeneration == metadataGeneration)
                return true;
            return metadataGeneration == SaveFormat.RecordingSchemaGeneration.Current
                && RecordingStore.IsRecordingSchemaCompatible(sidecarFormat, sidecarGeneration, out _, out bool upgrade)
                && upgrade;
        }

        /// <summary>
        /// Pure: the on-disk trajectory header names the recording's own layout and that layout is
        /// one this build reads (current, or older with a registered decode branch). Each recording
        /// keeps its own layout (design-recorder-format-step.md 4.1), so this never compares with
        /// the build's current number.
        /// </summary>
        internal static bool IsAcceptableSidecarVersionLag(int probeFormatVersion, int recordingFormatVersion)
        {
            return probeFormatVersion == recordingFormatVersion
                && TrajectorySidecarBinary.IsSupportedBinaryVersion(recordingFormatVersion);
        }

        /// <summary>
        /// #412: Normalize recordings whose <c>LoopIntervalSeconds</c> is below
        /// <see cref="LoopTiming.MinCycleDuration"/> while <c>LoopPlayback</c> is on.
        /// Such recordings otherwise hit <c>ResolveLoopInterval</c>'s defensive clamp on every
        /// frame. Sources include old synthetic-fixture saves (pre-#412 the RecordingBuilder
        /// persisted <c>loopIntervalSeconds=0</c>) and any hand-edited save file. Auto-repair
        /// to the effective loop duration (seamless loop at the recording's own length), falling
        /// back to <see cref="LoopTiming.DefaultLoopIntervalSeconds"/> when the
        /// trajectory can't supply a valid duration. <see cref="LoopTimeUnit.Auto"/> is left
        /// alone since the resolver pulls the value from the global slider instead.
        /// </summary>
        private static void NormalizeDegenerateLoopInterval(Recording rec)
        {
            if (rec == null || !rec.LoopPlayback) return;
            if (rec.LoopTimeUnit == LoopTimeUnit.Auto) return;
            if (rec.LoopIntervalSeconds >= LoopTiming.MinCycleDuration) return;

            double originalInterval = rec.LoopIntervalSeconds;
            double effectiveLoopDuration = GhostPlaybackEngine.EffectiveLoopDuration(rec);
            bool durationUsable = !double.IsNaN(effectiveLoopDuration)
                && !double.IsInfinity(effectiveLoopDuration)
                && effectiveLoopDuration >= LoopTiming.MinCycleDuration;
            double resolved = durationUsable
                ? effectiveLoopDuration
                : LoopTiming.DefaultLoopIntervalSeconds;

            rec.LoopIntervalSeconds = resolved;
            if (!RecordingStore.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Warn("Loop",
                    $"NormalizeDegenerateLoopInterval: recording '{rec.VesselName}' had " +
                    $"loopIntervalSeconds={originalInterval.ToString("R", ic)} " +
                    $"(below MinCycleDuration={LoopTiming.MinCycleDuration.ToString("R", ic)}s); " +
                    $"normalizing to {resolved.ToString("R", ic)}s " +
                    $"(effectiveLoopDuration={effectiveLoopDuration.ToString("R", ic)}s, " +
                    $"durationUsable={durationUsable}) — #412 auto-repair.");
            }
        }

        internal static SnapshotSidecarLoadSummary LoadSnapshotSidecarsFromPaths(
            Recording rec, string vesselPath, string ghostPath)
        {
            if (rec == null)
                throw new ArgumentNullException(nameof(rec));

            var summary = default(SnapshotSidecarLoadSummary);
            rec.VesselSnapshot = null;
            rec.GhostVisualSnapshot = null;

            bool vesselFileExists = !string.IsNullOrEmpty(vesselPath) && File.Exists(vesselPath);
            bool ghostFileExists = !string.IsNullOrEmpty(ghostPath) && File.Exists(ghostPath);

            summary.VesselState = TryLoadSnapshotSidecarIfPresent(
                vesselPath, rec, "vessel", out ConfigNode vesselNode);
            summary.GhostState = SnapshotSidecarLoadState.Missing;
            ConfigNode ghostNode = null;
            GhostSnapshotMode ghostSnapshotMode = rec.GhostSnapshotMode;

            if (summary.VesselState == SnapshotSidecarLoadState.Loaded)
                rec.VesselSnapshot = vesselNode;

            if (ghostSnapshotMode != GhostSnapshotMode.AliasVessel)
            {
                summary.GhostState = TryLoadSnapshotSidecarIfPresent(
                    ghostPath, rec, "ghost", out ghostNode);
                if (summary.GhostState == SnapshotSidecarLoadState.Loaded)
                    rec.GhostVisualSnapshot = ghostNode;
            }

            if (ghostSnapshotMode == GhostSnapshotMode.AliasVessel)
            {
                if (rec.VesselSnapshot != null)
                {
                    rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();
                }
                else
                {
                    summary.GhostState = TryLoadSnapshotSidecarIfPresent(
                        ghostPath, rec, "ghost", out ghostNode);
                    if (summary.GhostState == SnapshotSidecarLoadState.Loaded)
                    {
                        rec.GhostVisualSnapshot = ghostNode;
                        rec.VesselSnapshot = ghostNode.CreateCopy();
                        if (!RecordingStore.SuppressLogging)
                        {
                            ParsekLog.Warn("RecordingStore",
                                $"LoadRecordingFiles: missing vessel snapshot, recovered from ghost sidecar " +
                                $"{FormatSidecarContext(rec)} fileKind=ghost " +
                                $"vesselPath='{FormatPathForSidecarLog(vesselPath)}' " +
                                $"ghostPath='{FormatPathForSidecarLog(ghostPath)}'");
                        }
                    }
                    else if (!vesselFileExists && !ghostFileExists && !RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Warn("RecordingStore",
                            $"LoadRecordingFiles: no snapshot sidecar found " +
                            $"{FormatSidecarContext(rec)} fileKind=vessel+ghost " +
                            $"vesselPath='{FormatPathForSidecarLog(vesselPath)}' " +
                            $"ghostPath='{FormatPathForSidecarLog(ghostPath)}'");
                    }
                }
            }

            // Backward compat and resilience: only a genuinely missing ghost sidecar may
            // fall back to vessel visuals. Invalid/unsupported ghost files must surface as
            // hydration failures so salvage can preserve the distinct snapshot.
            if (summary.GhostState == SnapshotSidecarLoadState.Missing
                && rec.GhostVisualSnapshot == null
                && rec.VesselSnapshot != null)
            {
                rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();

                if (ghostSnapshotMode == GhostSnapshotMode.Unspecified)
                    ghostSnapshotMode = GhostSnapshotMode.AliasVessel;
                else if (ghostSnapshotMode == GhostSnapshotMode.Separate && !RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: missing ghost snapshot, fell back to vessel snapshot " +
                        $"{FormatSidecarContext(rec)} fileKind=ghost " +
                        $"vesselPath='{FormatPathForSidecarLog(vesselPath)}' " +
                        $"ghostPath='{FormatPathForSidecarLog(ghostPath)}'");
                }
            }

            if (ghostSnapshotMode == GhostSnapshotMode.Unspecified)
                ghostSnapshotMode = DetermineGhostSnapshotMode(rec);

            rec.GhostSnapshotMode = ghostSnapshotMode;

            // Backfill the launch-unique identity for recordings captured before the
            // RecordedVesselGuid field existed: the loaded snapshot already carries the
            // Vessel.id Guid as its top-level `pid` value. Prefer the vessel snapshot, fall
            // back to the ghost snapshot. No-op when the recording already carries a guid or
            // neither snapshot has one. Gives existing recordings the same relaunch protection
            // as freshly-captured ones without a schema migration.
            if (string.IsNullOrEmpty(rec.RecordedVesselGuid))
            {
                string backfilled = VesselLaunchIdentity.TryReadVesselGuid(rec.VesselSnapshot)
                    ?? VesselLaunchIdentity.TryReadVesselGuid(rec.GhostVisualSnapshot);
                if (!string.IsNullOrEmpty(backfilled))
                {
                    rec.RecordedVesselGuid = backfilled;
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("RecordingStore",
                            $"Backfilled launch guid {backfilled} from snapshot {FormatSidecarContext(rec)}");
                }
            }

            summary.FailureReason = DetermineSnapshotLoadFailureReason(summary, rec);
            return summary;
        }

        /// <summary>
        /// Re-hydrates <see cref="Recording.VesselSnapshot"/> from the on-disk
        /// <c>_vessel.craft</c> sidecar at <paramref name="vesselPath"/> when the
        /// transient in-memory copy was dropped. The in-memory snapshot is a
        /// transient cache that several sites null out (vessel-gone debris at
        /// ParsekFlight, the crew-unreserve pass, etc.); the sidecar is the
        /// durable source of truth (see the SaveRecordingFiles "do NOT delete"
        /// note). Returns true when a usable snapshot is present afterwards, and
        /// is a no-op (returns true) when one is already loaded. Path-explicit
        /// for unit testability.
        /// </summary>
        internal static bool TryHydrateVesselSnapshotFromPath(Recording rec, string vesselPath)
        {
            if (rec == null) return false;
            if (rec.VesselSnapshot != null) return true;
            // Negative cache: a prior call already confirmed no usable sidecar.
            // The spawn gate calls this per-frame, so without this a spawnable
            // leaf with a missing/unusable sidecar would stat disk every frame.
            if (rec.VesselSnapshotHydrationFailed) return false;
            // Empty path means the save context was unresolvable (e.g. mid scene
            // transition, or outside KSP in tests). That can be transient, so do
            // NOT poison the cache; let a later call retry once context exists.
            if (string.IsNullOrEmpty(vesselPath)) return false;
            vesselPath = ResolveLazyVesselSnapshotPath(rec, vesselPath);
            if (string.IsNullOrEmpty(vesselPath) || !File.Exists(vesselPath))
            {
                rec.VesselSnapshotHydrationFailed = true;
                return false;
            }

            SnapshotSidecarProbe probe;
            bool loadOk = SnapshotSidecarCodec.TryLoad(vesselPath, out ConfigNode node, out probe);
            if (loadOk && probe.Supported && node != null)
            {
                rec.VesselSnapshot = node;
                // Memory holds these bytes now; a resolved hash already names them.
                if (!rec.SidecarVersionsResolved || string.IsNullOrEmpty(rec.VesselSnapshotHash))
                {
                    try { rec.VesselSnapshotHash = SidecarContentHash.ComputeFile(vesselPath); }
                    catch (Exception ex)
                    {
                        if (!RecordingStore.SuppressLogging)
                            ParsekLog.Warn("RecordingStore",
                                $"Re-hydrate vessel snapshot: hash read failed {FormatSidecarContext(rec)} " +
                                $"ex={FormatExceptionForSidecarLog(ex)}");
                    }
                }
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("RecordingStore",
                        $"Re-hydrated vessel snapshot from sidecar for spawn {FormatSidecarContext(rec)} " +
                        $"(in-memory copy had been dropped; reloaded from _vessel.craft)");
                return true;
            }

            // Present but unusable (unsupported generation / invalid): cache the
            // failure too, since re-reading the same bad file every frame is pointless.
            rec.VesselSnapshotHydrationFailed = true;
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Warn("RecordingStore",
                    $"Re-hydrate vessel snapshot failed: sidecar present but unusable " +
                    $"{FormatSidecarContext(rec)} path='{FormatPathForSidecarLog(vesselPath)}' " +
                    SnapshotSidecarCodec.DescribeProbe(probe));
            return false;
        }

        /// <summary>
        /// Resolves the recording's <c>_vessel.craft</c> path and re-hydrates the
        /// snapshot from it. Returns false quietly when the path cannot be
        /// resolved (e.g. outside KSP in unit tests, where the save context is
        /// unavailable) or the sidecar is absent.
        /// </summary>
        internal static bool TryHydrateVesselSnapshotFromSidecar(Recording rec)
        {
            if (TryHydrateVesselSnapshotFromOwnSidecar(rec))
                return true;
            return rec != null && !rec.VesselSnapshotGivenAway
                && !string.IsNullOrEmpty(rec.RecordingId)
                && TryUseGhostSnapshotForDebrisSpawn(rec);
        }

        /// <summary>
        /// <see cref="TryHydrateVesselSnapshotFromSidecar"/> without the debris ghost-snapshot
        /// fallback: reads only the recording's own <c>_vessel.craft</c> (never a given-away
        /// one). For a caller that persists what it reads, such as the optimizer merge.
        /// </summary>
        internal static bool TryHydrateVesselSnapshotFromOwnSidecar(Recording rec)
        {
            if (rec == null) return false;
            if (rec.VesselSnapshot != null) return true;
            if (string.IsNullOrEmpty(rec.RecordingId)) return false;
            // A snapshot given away to a split's second half is never read back from the
            // stale file the next sidecar write deletes.
            if (rec.VesselSnapshotGivenAway)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.VerboseRateLimited("RecordingStore",
                        "given-away-hydrate|" + rec.RecordingId,
                        $"TryHydrateVesselSnapshotFromSidecar: skipped {FormatSidecarContext(rec)}: " +
                        "the snapshot was given away to a split's second half");
                return false;
            }

            string vesselPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
            return TryHydrateVesselSnapshotFromPath(rec, vesselPath);
        }

        /// <summary>
        /// The ship a recording ended as, for a reader that only looks: the one in memory, else a copy read
        /// from its own sidecar and not kept, so the recording stays as it was. Null when there is none.
        /// </summary>
        internal static ConfigNode ReadVesselSnapshotWithoutKeeping(Recording rec)
        {
            if (rec == null || rec.VesselSnapshot != null) return rec?.VesselSnapshot;
            if (string.IsNullOrEmpty(rec.RecordingId) || rec.VesselSnapshotGivenAway) return null;
            string path = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
            if (string.IsNullOrEmpty(path)) return null;
            path = ResolveLazyVesselSnapshotPath(rec, path);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return SnapshotSidecarCodec.TryLoad(path, out ConfigNode node, out SnapshotSidecarProbe probe) && probe.Supported
                ? node : null;
        }

        /// <summary>
        /// A debris recording committed by a build before todo
        /// REPLAY-ORBITING-DEBRIS-NOT-RESTORED had its spawn snapshot dropped at commit (debris
        /// was ghost-only then), so it never got a <c>_vessel.craft</c>. Its ghost snapshot is
        /// the same vessel (the commit copied the spawn snapshot into it, or it was captured at
        /// the separation). An orbiting or escaping piece is placed from the recording's own
        /// terminal orbit, so the ghost snapshot spawns it; a landed or splashed one would be
        /// placed at the separation point, so it is not (<see cref="HasRecordedOrbitForGhostSpawn"/>). Only once the sidecar is confirmed
        /// missing or unusable (<see cref="Recording.VesselSnapshotHydrationFailed"/>), so a
        /// present sidecar always wins. Debris only: a vessel the player chose to keep as a
        /// ghost stays one. Returns true when a spawn snapshot is present afterwards.
        /// </summary>
        internal static bool HasRecordedOrbitForGhostSpawn(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;
            if (rec.TerminalStateValue == TerminalState.Orbiting)
                return rec.TerminalOrbitSemiMajorAxis > 0.0;
            return Recording.IsEscapeTrajectoryTerminal(rec);
        }

        internal static bool TryUseGhostSnapshotForDebrisSpawn(Recording rec)
        {
            if (rec == null) return false;
            if (rec.VesselSnapshot != null) return true;
            if (!rec.IsDebris || rec.GhostVisualSnapshot == null
                || !rec.VesselSnapshotHydrationFailed)
                return false;
            // The ghost snapshot is the separation-time vessel, so only a spawn placed from
            // the recording's own terminal orbit is right with it; a surface ending would be
            // placed where the piece separated, not where it came down.
            if (!HasRecordedOrbitForGhostSpawn(rec))
                return false;
            rec.VesselSnapshot = rec.GhostVisualSnapshot.CreateCopy();
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("RecordingStore",
                    $"Debris spawn snapshot taken from the ghost snapshot {FormatSidecarContext(rec)} " +
                    "(no _vessel.craft: committed while debris was ghost-only)");
            return true;
        }

        /// <summary>
        /// The path a lazy vessel-snapshot hydration reads: a recording hydrated inside a
        /// Cold load follows the version its save named (head when the head matches, the
        /// retained version otherwise, nothing when neither holds it). Any other recording
        /// with a known hash reads its own bytes too when a version holds them (a committed
        /// recording a restore attempt resumed in place: the attempt's save wrote the head),
        /// and reads the head otherwise, as before.
        /// </summary>
        internal static string ResolveLazyVesselSnapshotPath(Recording rec, string headPath)
        {
            if (rec == null || string.IsNullOrEmpty(rec.VesselSnapshotHash))
                return headPath;
            SidecarResolution r = SidecarVersionResolution.Resolve(
                headPath, rec.RecordingId, SidecarKind.Vessel, rec.VesselSnapshotHash);
            if (!rec.SidecarVersionsResolved && r.Source == SidecarResolveSource.Unresolved)
                return headPath;
            return r.ReadPath;
        }

        private static SnapshotSidecarLoadState TryLoadSnapshotSidecarIfPresent(
            string path, Recording rec, string label, out ConfigNode node)
        {
            node = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return SnapshotSidecarLoadState.Missing;

            SnapshotSidecarProbe probe;
            bool loadOk = SnapshotSidecarCodec.TryLoad(path, out node, out probe);
            if (loadOk && probe.Supported && node != null)
                return SnapshotSidecarLoadState.Loaded;

            SnapshotSidecarLoadState state = probe.Success && !probe.Supported
                ? SnapshotSidecarLoadState.Unsupported
                : SnapshotSidecarLoadState.Invalid;

            if (!RecordingStore.SuppressLogging)
            {
                string context = FormatSidecarContext(rec);
                if (state == SnapshotSidecarLoadState.Unsupported)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: unsupported {label} snapshot sidecar {context} " +
                        $"fileKind={label} path='{FormatPathForSidecarLog(path)}' " +
                        SnapshotSidecarCodec.DescribeProbe(probe));
                }
                else
                {
                    ParsekLog.Warn("RecordingStore",
                        $"LoadRecordingFiles: invalid {label} snapshot sidecar {context} " +
                        $"fileKind={label} path='{FormatPathForSidecarLog(path)}' " +
                        SnapshotSidecarCodec.DescribeProbe(probe));
                }
            }

            return state;
        }

        internal static string DetermineSnapshotLoadFailureReason(
            SnapshotSidecarLoadSummary summary, Recording rec)
        {
            if (rec == null)
                return null;

            if (rec.VesselSnapshot == null)
            {
                if (summary.VesselState == SnapshotSidecarLoadState.Invalid)
                    return "snapshot-vessel-invalid";
                if (summary.VesselState == SnapshotSidecarLoadState.Unsupported)
                    return "snapshot-vessel-unsupported";
            }

            if (rec.GhostVisualSnapshot == null)
            {
                if (summary.GhostState == SnapshotSidecarLoadState.Invalid)
                    return "snapshot-ghost-invalid";
                if (summary.GhostState == SnapshotSidecarLoadState.Unsupported)
                    return "snapshot-ghost-unsupported";
            }

            return null;
        }

        internal static void ReconcileReadableSidecarMirrorsForKnownRecordings(
            IEnumerable<Recording> committedRecordings,
            RecordingTree pendingTree)
        {
            var seenRecordingIds = new HashSet<string>(StringComparer.Ordinal);
            int attempted = 0;
            int failed = 0;

            ReconcileReadableSidecarMirrorsForRecordingSet(
                committedRecordings, seenRecordingIds, ref attempted, ref failed);

            if (pendingTree != null && pendingTree.Recordings != null)
            {
                ReconcileReadableSidecarMirrorsForRecordingSet(
                    pendingTree.Recordings.Values, seenRecordingIds, ref attempted, ref failed);
            }

            if (!RecordingStore.SuppressLogging && attempted > 0)
            {
                ParsekLog.Info("RecordingStore",
                    $"Readable sidecar mirror reconcile pass: attempted={attempted} failed={failed} " +
                    $"enabled={ShouldWriteReadableSidecarMirrors()}");
            }
        }

        internal static bool SaveRecordingFilesToPathsForTesting(
            Recording rec, string precPath, string vesselPath, string ghostPath, bool incrementEpoch = true)
        {
            return SaveRecordingFilesToPathsInternal(rec, precPath, vesselPath, ghostPath, incrementEpoch);
        }

        internal static bool ReconcileReadableSidecarMirrorsToPathsForTesting(
            Recording rec, string precPath, string vesselPath, string ghostPath)
        {
            ReadableMirrorReconcileSummary summary = ReconcileReadableSidecarMirrors(
                rec, precPath, vesselPath, ghostPath, GetExpectedGhostSnapshotMode(rec));
            return !summary.Failed;
        }

        /// <summary>
        /// The save gate's currency check through <see cref="SidecarVerifiedStamps"/>: when a stamp
        /// holds this recording's id, epoch, expected snapshots, paths and the three files' length and
        /// write time, the files are current without reading them. Otherwise runs the deep check
        /// (<see cref="AreRecordingFilesCurrentAtPaths"/>) and stamps a pass. Same result as the
        /// deep check for every input the stamp holds.
        /// </summary>
        internal static bool AreRecordingFilesCurrentForSave(Recording rec, out string reason)
        {
            return AreRecordingFilesCurrentForSave(rec, null, out reason);
        }

        /// <summary>
        /// As <see cref="AreRecordingFilesCurrentForSave(Recording, out string)"/>, with the
        /// recordings folder already listed (null: each file is asked). A listing taken before this
        /// recording's files were written must not be passed.
        /// </summary>
        internal static bool AreRecordingFilesCurrentForSave(
            Recording rec, SidecarFolderListing listing, out string reason)
        {
            reason = null;
            if (rec == null)
            {
                reason = "recording-null";
                return false;
            }

            if (!RecordingPaths.ValidateRecordingId(rec.RecordingId))
            {
                reason = "recording-id-invalid";
                return false;
            }

            string precPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            string vesselPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
            string ghostPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
            return AreRecordingFilesCurrentAtPathsStamped(
                rec, precPath, vesselPath, ghostPath, out reason, out _, listing);
        }

        /// <summary>Whether a trajectory was ever written for this recording; when not,
        /// <paramref name="reason"/> is the deep check's own <c>trajectory-missing</c>.</summary>
        internal static bool TrajectoryFileExists(Recording rec, out string reason)
        {
            string path = RecordingPaths.ValidateRecordingId(rec?.RecordingId)
                ? RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId))
                : null;
            bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);
            reason = exists ? null : "trajectory-missing";
            return exists;
        }

        /// <summary>
        /// <see cref="AreRecordingFilesCurrentAtPaths"/> memoized by <see cref="SidecarVerifiedStamps"/>.
        /// The file states are read before the deep check, so a file that changes during it is a
        /// miss on the next call.
        /// </summary>
        internal static bool AreRecordingFilesCurrentAtPathsStamped(
            Recording rec, string precPath, string vesselPath, string ghostPath,
            out string reason, out bool fromStamp, SidecarFolderListing listing = null)
        {
            fromStamp = false;
            reason = null;
            if (rec == null)
            {
                reason = "recording-null";
                return false;
            }

            if (string.IsNullOrEmpty(precPath))
                return AreRecordingFilesCurrentAtPaths(rec, precPath, vesselPath, ghostPath, out reason);

            // The folder's listing answers first, without a question to the disk; what it does not
            // confirm is asked file by file, and only those answers are ever stamped.
            SidecarVerifiedStamps.Stamp current = DescribeForStamp(rec, precPath, vesselPath, ghostPath);
            if (listing != null
                && listing.TryGetState(precPath, out current.Prec)
                && listing.TryGetState(vesselPath, out current.Vessel)
                && listing.TryGetState(ghostPath, out current.Ghost)
                && SidecarVerifiedStamps.IsVerified(current))
            {
                fromStamp = true;
                return true;
            }

            current.ReadFileStates();
            if (SidecarVerifiedStamps.IsVerified(current))
            {
                fromStamp = true;
                return true;
            }

            bool ok = AreRecordingFilesCurrentAtPaths(rec, precPath, vesselPath, ghostPath, out reason);
            if (ok)
                SidecarVerifiedStamps.Record(current);
            else
                SidecarVerifiedStamps.Forget(precPath);
            return ok;
        }

        /// <summary>
        /// What a stamp of this recording holds besides the file states. The accepted format is the
        /// recording's own layout, the number the deep check compares the .prec header with: a
        /// lifted merge target (its number moved 1 -> 2) misses the stamp its v1 file earned and is
        /// deep-checked, which then rewrites it.
        /// </summary>
        private static SidecarVerifiedStamps.Stamp DescribeForStamp(
            Recording rec, string precPath, string vesselPath, string ghostPath)
        {
            return SidecarVerifiedStamps.Describe(
                rec.RecordingId,
                rec.SidecarEpoch,
                rec.RecordingFormatVersion,
                RecordingStore.CurrentRecordingSchemaGeneration,
                SnapshotSidecarCodec.CurrentFormatVersion,
                rec.VesselSnapshot != null,
                IsGhostSnapshotExpectedForSave(rec),
                precPath, vesselPath, ghostPath);
        }

        private static bool IsGhostSnapshotExpectedForSave(Recording rec)
        {
            return GetExpectedGhostSnapshotMode(rec) == GhostSnapshotMode.Separate
                && rec.GhostVisualSnapshot != null;
        }

        /// <summary>
        /// True when the recording names no trajectory hash, or its <c>.prec</c> head holds
        /// exactly the bytes it names. A head that holds other bytes (another copy of the same
        /// id wrote it) returns false with <c>head-holds-other-bytes</c>.
        /// </summary>
        internal static bool TrajectoryHeadHoldsNamedBytes(Recording rec, out string reason)
        {
            reason = null;
            if (rec == null || string.IsNullOrEmpty(rec.PrecHash)
                || !RecordingPaths.ValidateRecordingId(rec.RecordingId))
                return true;
            string headPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            if (string.IsNullOrEmpty(headPath) || !File.Exists(headPath))
            {
                reason = "trajectory-missing";
                return false;
            }
            string headHash;
            try { headHash = SidecarContentHash.ComputeFile(headPath); }
            catch (Exception ex)
            {
                reason = "head-hash-unreadable: " + FormatExceptionForSidecarLog(ex);
                return false;
            }
            if (string.Equals(headHash, rec.PrecHash, StringComparison.Ordinal))
                return true;
            reason = "head-holds-other-bytes";
            return false;
        }

        /// <summary>
        /// True when the recording's head files are not its own but the bytes its named hashes
        /// point at are all on disk (at least one as a retained version) and pass the same
        /// currency checks there. That is a committed recording whose id a restore attempt
        /// resumed in place: the attempt's save wrote the head and retained the committed
        /// bytes under their hash, so the committed copy is current without a rewrite (a
        /// rewrite would advance its sidecar epoch and move the committed history before any
        /// merge). False with a reason otherwise; the caller then checks or rewrites the head.
        /// </summary>
        internal static bool AreRecordingFilesCurrentThroughNamedVersions(Recording rec, out string reason)
        {
            reason = null;
            if (rec == null)
            {
                reason = "recording-null";
                return false;
            }
            if (string.IsNullOrEmpty(rec.PrecHash))
            {
                reason = "no-named-prec-hash";
                return false;
            }
            string id = rec.RecordingId;
            if (!RecordingPaths.ValidateRecordingId(id))
            {
                reason = "recording-id-invalid";
                return false;
            }

            SidecarResolution prec = SidecarVersionResolution.Resolve(
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id)),
                id, SidecarKind.Prec, rec.PrecHash);
            SidecarResolution vessel = SidecarVersionResolution.Resolve(
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id)),
                id, SidecarKind.Vessel, rec.VesselSnapshotHash);
            SidecarResolution ghost = SidecarVersionResolution.Resolve(
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(id)),
                id, SidecarKind.Ghost, rec.GhostSnapshotHash);

            var all = new[] { prec, vessel, ghost };
            bool anyVersion = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Source == SidecarResolveSource.Unresolved)
                {
                    reason = "named-hash-unresolved:" + SidecarVersions.Label(all[i].Kind);
                    return false;
                }
                if (all[i].Source == SidecarResolveSource.Version)
                    anyVersion = true;
            }
            if (!anyVersion)
            {
                reason = "no-retained-version";
                return false;
            }

            return AreRecordingFilesCurrentAtPaths(
                rec, prec.ReadPath, vessel.ReadPath, ghost.ReadPath, out reason);
        }

        /// <summary>
        /// True when the files memory names for <paramref name="rec"/> are still on disk, as heads or
        /// retained versions; a head that cannot be opened right now counts as there. False without
        /// a named trajectory, and for a recording kept because the bytes it names did not read.
        /// </summary>
        internal static bool NamesFilesStillOnDisk(Recording rec)
        {
            if (rec == null || rec.SidecarUnreadableKept || string.IsNullOrEmpty(rec.PrecHash)
                || !RecordingPaths.ValidateRecordingId(rec.RecordingId))
                return false;
            string id = rec.RecordingId;
            return NamedBytesStillOnDisk(id, SidecarKind.Prec, rec.PrecHash,
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id)))
                && NamedBytesStillOnDisk(id, SidecarKind.Vessel, rec.VesselSnapshotHash,
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id)))
                && NamedBytesStillOnDisk(id, SidecarKind.Ghost, rec.GhostSnapshotHash,
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(id)));
        }

        private static bool NamedBytesStillOnDisk(string id, SidecarKind kind, string namedHash, string headPath)
        {
            return SidecarVersionResolution.Resolve(headPath, id, kind, namedHash).Source
                    != SidecarResolveSource.Unresolved
                || SidecarLockRetry.ExistsButCannotBeOpened(headPath);
        }

        /// <summary>The currency check's reason for a file still held by another program at the
        /// wait cap: nothing is known about its bytes.</summary>
        internal const string HeldByAnotherProgramReason = "held-by-another-program";

        internal static bool AreRecordingFilesCurrentAtPaths(
            Recording rec, string precPath, string vesselPath, string ghostPath, out string reason)
        {
            reason = null;
            if (rec == null)
            {
                reason = "recording-null";
                return false;
            }

            SidecarVerifiedStamps.CountDeepCheck();
            if (string.IsNullOrEmpty(precPath) || !File.Exists(precPath))
            {
                reason = "trajectory-missing";
                return false;
            }

            // A file another program holds cannot be checked: wait for it like the write and the
            // load do. Read before it is free, the trajectory probe throws, which would end the
            // whole save.
            int lockWaitedMs = 0;
            if (!SidecarLockRetry.WaitUntilFree(precPath, ref lockWaitedMs)
                || !SidecarLockRetry.WaitUntilFree(vesselPath, ref lockWaitedMs)
                || !SidecarLockRetry.WaitUntilFree(ghostPath, ref lockWaitedMs))
            {
                reason = HeldByAnotherProgramReason;
                return false;
            }

            TrajectorySidecarProbe trajectoryProbe;
            bool probed;
            try
            {
                probed = TryProbeTrajectorySidecar(precPath, out trajectoryProbe);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                reason = ex is IOException io && SidecarLockRetry.IsSharingOrLockViolation(io)
                    ? HeldByAnotherProgramReason
                    : "trajectory-unreadable:" + ex.GetType().Name;
                return false;
            }
            if (!probed)
            {
                reason = "trajectory-invalid";
                return false;
            }

            if (!trajectoryProbe.Supported)
            {
                reason = string.IsNullOrEmpty(trajectoryProbe.FailureReason)
                    ? "trajectory-unsupported"
                    : trajectoryProbe.FailureReason;
                return false;
            }

            if (!string.Equals(trajectoryProbe.RecordingId, rec.RecordingId, StringComparison.Ordinal))
            {
                reason = "trajectory-id-mismatch";
                return false;
            }

            // The header must name the recording's own layout, never the build's current one
            // (design-recorder-format-step.md 4.1, 7): a v1 file under a v1 recording is current
            // and is not rewritten for its version alone. A file in another layout than the
            // recording's (a lifted merge target) is rewritten in the recording's layout.
            if (trajectoryProbe.FormatVersion != rec.RecordingFormatVersion)
            {
                reason = "trajectory-layout-mismatch";
                return false;
            }

            if (trajectoryProbe.SchemaGeneration != RecordingStore.CurrentRecordingSchemaGeneration)
            {
                reason = "trajectory-schema-mismatch";
                return false;
            }

            if (trajectoryProbe.SidecarEpoch != rec.SidecarEpoch)
            {
                reason = "trajectory-epoch-mismatch";
                return false;
            }

            // Header probe accepts a .prec truncated past the header. Run
            // a full-payload validation decode into a scratch payload so
            // a corrupt payload trips the save gate, forces the caller to
            // rewrite from the in-memory recording, and avoids certifying
            // a sidecar the next load would mark SidecarLoadFailed.
            SidecarVerifiedStamps.CountPayloadRead();
            if (!TrajectorySidecarBinary.TryValidatePayload(
                    precPath, trajectoryProbe, out string trajectoryPayloadReason))
            {
                reason = "trajectory-payload-invalid: " + (trajectoryPayloadReason ?? "<unknown>");
                return false;
            }

            if (!IsSnapshotSidecarCurrentForSave(
                    vesselPath,
                    rec.VesselSnapshot != null,
                    "vessel",
                    out reason))
            {
                return false;
            }

            bool ghostExpected = IsGhostSnapshotExpectedForSave(rec);
            if (!IsSnapshotSidecarCurrentForSave(
                    ghostPath,
                    ghostExpected,
                    "ghost",
                    out reason))
            {
                return false;
            }

            return true;
        }

        private static bool IsSnapshotSidecarCurrentForSave(
            string path,
            bool expected,
            string label,
            out string reason)
        {
            reason = null;
            bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);
            if (!exists)
            {
                if (!expected)
                    return true;

                reason = $"snapshot-{label}-missing";
                return false;
            }

            // Header probe accepts a .craft with valid magic+version
            // but a corrupt compressed payload or bad CRC32. Decompress and
            // verify the CRC32 of the payload (SnapshotSidecarCodec.TryVerifyPayload)
            // so a payload-corrupt snapshot trips the save gate and forces the
            // caller to rewrite from the in-memory rec instead of certifying a
            // sidecar that the next load would mark SidecarLoadFailed. The
            // ConfigNode parse TryLoad adds is not repeated here: a payload whose
            // CRC matches is byte-for-byte what the codec serialized, and a
            // rewrite from memory would serialize the same kind of text again.
            SnapshotSidecarProbe probe;
            SidecarVerifiedStamps.CountPayloadRead();
            bool loadOk = SnapshotSidecarCodec.TryVerifyPayload(path, out probe);

            if (!probe.Success)
            {
                reason = $"snapshot-{label}-invalid";
                return false;
            }

            if (!probe.Supported)
            {
                reason = string.IsNullOrEmpty(probe.FailureReason)
                    ? $"snapshot-{label}-unsupported"
                    : probe.FailureReason;
                return false;
            }

            if (!loadOk)
            {
                reason = string.IsNullOrEmpty(probe.FailureReason)
                    ? $"snapshot-{label}-payload-invalid"
                    : $"snapshot-{label}-payload-invalid: " + probe.FailureReason;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Bug #585 follow-up: a recording whose sidecar load failed (most often
        /// bug #270's stale-sidecar-epoch mitigation on a Re-Fly quicksave) sits
        /// in memory with empty trajectory + null snapshots, while the on-disk
        /// .prec still holds the original mission's data. If the recorder never
        /// rebinds (any non-active recording in the loaded tree), writing the
        /// empty in-memory state back to disk would clobber the original .prec
        /// — permanently destroying user data. PR #558 fixed this for the
        /// active recording (recorder rebind repopulates it) but did nothing
        /// for siblings; the playtest at <c>logs/2026-04-25_2210_refly-bugs/</c>
        /// caught a sibling launch recording (22c28f04…) being overwritten with
        /// <c>points=0 orbitSegments=0 trackSections=0 wroteVessel=False</c> on
        /// scene exit. This guard returns true when both flags are set and the
        /// in-memory state has no recorded data: the saver must skip the write
        /// to preserve the on-disk .prec.
        /// </summary>
        internal static bool ShouldSkipSaveToPreserveStaleSidecar(Recording rec)
        {
            if (rec == null) return false;
            if (!rec.SidecarLoadFailed) return false;

            int pointCount = rec.Points?.Count ?? 0;
            int orbitSegCount = rec.OrbitSegments?.Count ?? 0;
            int trackSectionCount = rec.TrackSections?.Count ?? 0;
            int partEventCount = rec.PartEvents?.Count ?? 0;
            int flagEventCount = rec.FlagEvents?.Count ?? 0;
            int segmentEventCount = rec.SegmentEvents?.Count ?? 0;
            bool hasVessel = rec.VesselSnapshot != null;
            bool hasGhost = rec.GhostVisualSnapshot != null;

            return pointCount == 0
                && orbitSegCount == 0
                && trackSectionCount == 0
                && partEventCount == 0
                && flagEventCount == 0
                && segmentEventCount == 0
                && !hasVessel
                && !hasGhost;
        }

        internal static bool TryBuildTrajectoryShrinkageWarningForSave(
            Recording rec,
            string precPath,
            bool incrementEpoch,
            out string warning)
        {
            warning = null;
            if (rec == null || string.IsNullOrEmpty(precPath) || !File.Exists(precPath))
                return false;

            TrajectoryPersistenceSummary incoming = SummarizeTrajectoryForWrite(rec);
            if (!incoming.SectionAuthoritative || incoming.EffectivePointCount > 1)
                return false;

            if (!TrySummarizeExistingTrajectorySidecar(precPath, rec, out TrajectoryPersistenceSummary existing))
                return false;

            const int existingPointThreshold = 10;
            if (existing.EffectivePointCount < existingPointThreshold)
                return false;

            int nextSidecarEpoch = rec.SidecarEpoch + (incrementEpoch ? 1 : 0);
            warning = string.Format(
                CultureInfo.InvariantCulture,
                "SaveRecordingFiles: near-empty section-authoritative trajectory will overwrite richer existing sidecar " +
                "recId={0} currentEpoch={1} nextEpoch={2} existingProbeRecordingId={3} " +
                "existingProbeEpoch={4} existingProbeVersion={5} existingProbeEncoding={6} " +
                "existingPoints={7} incomingPoints={8} existingSections={9} incomingSections={10} " +
                "sectionAuthoritative={11} path='{12}' - continuing normal save (diagnostic only)",
                string.IsNullOrEmpty(rec.RecordingId) ? "<none>" : rec.RecordingId,
                rec.SidecarEpoch,
                nextSidecarEpoch,
                string.IsNullOrEmpty(existing.ProbeRecordingId) ? "<none>" : existing.ProbeRecordingId,
                existing.ProbeSidecarEpoch,
                existing.ProbeFormatVersion,
                existing.ProbeEncoding,
                existing.EffectivePointCount,
                incoming.EffectivePointCount,
                existing.TrackSectionCount,
                incoming.TrackSectionCount,
                incoming.SectionAuthoritative,
                FormatPathForSidecarLog(precPath));
            return true;
        }

        private struct TrajectoryPersistenceSummary
        {
            public int EffectivePointCount;
            public int TrackSectionCount;
            public bool SectionAuthoritative;
            public string ProbeRecordingId;
            public int ProbeSidecarEpoch;
            public int ProbeFormatVersion;
            public TrajectorySidecarEncoding ProbeEncoding;
        }

        private static TrajectoryPersistenceSummary SummarizeTrajectoryForWrite(Recording rec)
        {
            var summary = new TrajectoryPersistenceSummary
            {
                TrackSectionCount = rec?.TrackSections?.Count ?? 0,
                SectionAuthoritative = TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(rec)
            };

            if (rec == null)
                return summary;

            if (summary.SectionAuthoritative)
            {
                var rebuiltPoints = new List<TrajectoryPoint>();
                TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(rec.TrackSections, rebuiltPoints);
                summary.EffectivePointCount = rebuiltPoints.Count;
            }
            else
            {
                summary.EffectivePointCount = rec.Points?.Count ?? 0;
            }

            return summary;
        }

        private static bool TrySummarizeExistingTrajectorySidecar(
            string precPath,
            Recording rec,
            out TrajectoryPersistenceSummary summary)
        {
            summary = default(TrajectoryPersistenceSummary);

            try
            {
                // Quiet probe: silences the routine "encoding=... version=..." Verbose
                // line that fires on every successful probe. Warns for unsupported
                // or foreign sidecars still fire: those are real diagnostics. The
                // decode itself writes no line (no read summary, no heal line), so
                // this per-save preflight needs no SuppressLogging scope around it.
                if (!TryLoadTrajectoryPayloadFromPath(
                        precPath, quietProbe: true,
                        out RecordingTrajectoryPayload existing, out TrajectorySidecarProbe probe))
                {
                    return false;
                }

                // The id a cold load of this file into the caller would carry: the
                // caller's own, or the sidecar's when the caller has none.
                string recordingId = string.IsNullOrEmpty(rec?.RecordingId)
                    ? existing.ProbeRecordingId
                    : rec.RecordingId;
                TrajectorySidecarBinary.LogDroppedNonMonotonic(
                    recordingId, existing.Stats.DroppedNonMonotonicPoints);

                summary = new TrajectoryPersistenceSummary
                {
                    EffectivePointCount = existing.Points.Count,
                    TrackSectionCount = existing.TrackSections.Count,
                    SectionAuthoritative = TrajectoryTextSidecarCodec.HasTrackSectionPayloadMatchingFlatTrajectory(
                        existing.TrackSections, existing.Points, existing.OrbitSegments, recordingId,
                        allowRelativeSections: true),
                    ProbeRecordingId = probe.RecordingId,
                    ProbeSidecarEpoch = probe.SidecarEpoch,
                    ProbeFormatVersion = probe.FormatVersion,
                    ProbeEncoding = probe.Encoding
                };
                return true;
            }
            catch (Exception ex)
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles: unable to evaluate trajectory shrink diagnostic for {rec?.RecordingId ?? "<null>"} " +
                        $"path='{FormatPathForSidecarLog(precPath)}' error={FormatExceptionForSidecarLog(ex)}");
                }
                return false;
            }
        }

        private static void ReconcileReadableSidecarMirrorsForRecordingSet(
            IEnumerable<Recording> recordings,
            HashSet<string> seenRecordingIds,
            ref int attempted,
            ref int failed)
        {
            if (recordings == null)
                return;

            foreach (var rec in recordings)
            {
                if (rec == null
                    || string.IsNullOrEmpty(rec.RecordingId)
                    || !seenRecordingIds.Add(rec.RecordingId))
                {
                    continue;
                }

                attempted++;
                if (!ReconcileReadableSidecarMirrorsForRecording(rec))
                    failed++;
            }
        }

        private static bool ReconcileReadableSidecarMirrorsForRecording(Recording rec)
        {
            if (rec == null)
                return true;

            if (!RecordingPaths.ValidateRecordingId(rec.RecordingId))
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"Readable sidecar mirror reconcile skipped invalid recording id '{rec.RecordingId}'");
                }
                return false;
            }

            string precPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            string vesselPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
            string ghostPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));

            if (string.IsNullOrEmpty(precPath)
                || string.IsNullOrEmpty(vesselPath)
                || string.IsNullOrEmpty(ghostPath))
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"Readable sidecar mirror reconcile skipped unresolved path(s) for {rec.RecordingId}");
                }
                return false;
            }

            ReadableMirrorReconcileSummary summary = ReconcileReadableSidecarMirrors(
                rec, precPath, vesselPath, ghostPath, GetExpectedGhostSnapshotMode(rec));
            if (summary.Failed && !RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("RecordingStore",
                    $"Readable sidecar mirror reconcile failed for {rec.RecordingId}: {summary.FailureReason}");
            }

            return !summary.Failed;
        }

        private static bool SaveRecordingFilesToPathsInternal(
            Recording rec, string precPath, string vesselPath, string ghostPath, bool incrementEpoch)
        {
            // Bug #585 follow-up: do NOT clobber a stale-sidecar .prec with empty
            // in-memory state. See ShouldSkipSaveToPreserveStaleSidecar for the
            // full rationale. The recording stays FilesDirty so future saves
            // continue to no-op (avoiding a silent stale-state-write race if the
            // hydration ever recovers later in the session). The on-disk .prec
            // and snapshots are preserved untouched, including the existing
            // SidecarEpoch — they remain authoritative until either the recorder
            // rebinds (TryRestoreActiveTreeNode salvage path clears the flag) or
            // the user invokes a destructive recording-deletion path.
            // A recording a restore kept although its files could not be read
            // (Recording.SidecarUnreadableKept): while nothing new was recorded into it, its
            // files are the only copy of its data, so no write replaces them. It stays dirty; its
            // save node keeps naming the epoch and hashes of those files. Once something was
            // added to it (the player flew it, the background recorder sampled it, a finalize
            // appended a tail), its files are read again first: what they hold goes under what
            // memory gathered, so the write loses neither (ResolveUnreadableKeepBeforeWrite).
            if (rec.SidecarUnreadableKept)
            {
                int payload = PayloadSizeForUnreadableKeep(rec);
                if (payload == rec.SidecarUnreadableKeptPayloadSize)
                {
                    if (!RecordingStore.SuppressLogging)
                    {
                        ParsekLog.WarnRateLimited("RecordingStore", "unreadable-kept-write|" + rec.RecordingId,
                            $"SaveRecordingFiles: skipping write for {rec.RecordingId} " +
                            $"(kept although its files could not be read, reason='{rec.SidecarLoadFailureReason ?? "<none>"}') " +
                            "- its files stay as they are for a later load to read");
                    }
                    return true;
                }
                if (!ResolveUnreadableKeepBeforeWrite(rec, payload, precPath, vesselPath, ghostPath))
                    return true;
            }

            if (ShouldSkipSaveToPreserveStaleSidecar(rec))
            {
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles: skipping write for {rec.RecordingId} " +
                        $"(SidecarLoadFailed=True reason='{rec.SidecarLoadFailureReason ?? "<none>"}' " +
                        $"in-memory state empty) — preserving on-disk .prec to avoid data loss " +
                        $"(bug #585 follow-up: empty-state save would clobber stale-sidecar .prec)");
                }
                // Leave FilesDirty unchanged so subsequent OnSave passes will
                // re-evaluate and skip again until the flag is cleared.
                return true;
            }

            if (TryBuildTrajectoryShrinkageWarningForSave(
                    rec,
                    precPath,
                    incrementEpoch,
                    out string shrinkWarning)
                && !RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("RecordingStore", shrinkWarning);
            }

            int originalSidecarEpoch = rec.SidecarEpoch;
            GhostSnapshotMode originalGhostSnapshotMode = rec.GhostSnapshotMode;
            GhostSnapshotMode ghostSnapshotMode = DetermineGhostSnapshotMode(rec);
            rec.GhostSnapshotMode = ghostSnapshotMode;
            bool wroteVesselSnapshot = false;
            bool wroteGhostSnapshot = false;
            bool deletedStaleGhostSnapshot = false;
            bool deletedGivenAwayVesselSnapshot = false;
            bool clearGivenAwayVesselSnapshot = false;
            var changes = new List<SidecarFileCommitBatch.StagedChange>();

            try
            {
                // Bug #270 / #290: sidecar epoch synchronization.
                // On OnSave (incrementEpoch=true): advance the epoch before writing so
                // .prec and .sfs (written later by SaveRecordingInto) stay in sync.
                // On out-of-band writes (incrementEpoch=false): preserve the current epoch
                // so the .prec matches the last OnSave's .sfs. Without this, BgRecorder
                // and scene-exit force-writes would advance the epoch independently,
                // causing false-positive staleness on quickload (bug #290).
                if (incrementEpoch)
                    rec.SidecarEpoch++;

                // Hashed kinds (design-load-restores-the-save.md 4.4): the replaced head is
                // retained as a version, and memory takes the hash of the bytes written.
                SidecarFileCommitBatch.StagedChange precChange = SidecarFileCommitBatch.StageRetainedWrite(
                    path => WriteTrajectorySidecar(path, rec, rec.SidecarEpoch),
                    precPath, rec.RecordingId, SidecarKind.Prec);
                changes.Add(precChange);

                SnapshotHeadWrite vesselWrite = null;
                SnapshotHeadWrite ghostWrite = null;
                if (rec.VesselSnapshot != null)
                {
                    vesselWrite = StageSnapshotUnlessUnchanged(
                        rec.VesselSnapshot, vesselPath, rec.RecordingId, SidecarKind.Vessel, changes);
                    wroteVesselSnapshot = vesselWrite.Change != null;
                }
                else if (rec.VesselSnapshotGivenAway)
                {
                    // The snapshot went to a split's second half: the file on disk is that
                    // half's end, not this recording's. Delete it (retained as a version, so an
                    // older save naming it still loads); keeping it would hand it back to this
                    // recording on the next load (todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9).
                    if (!string.IsNullOrEmpty(vesselPath) && File.Exists(vesselPath))
                    {
                        changes.Add(SidecarFileCommitBatch.RetainedDelete(
                            vesselPath, rec.RecordingId, SidecarKind.Vessel));
                        deletedGivenAwayVesselSnapshot = true;
                    }
                    clearGivenAwayVesselSnapshot = true;
                }

                if (ghostSnapshotMode == GhostSnapshotMode.Separate && rec.GhostVisualSnapshot != null)
                {
                    if (string.IsNullOrEmpty(ghostPath))
                    {
                        if (!RecordingStore.SuppressLogging)
                        {
                            ParsekLog.Warn("RecordingStore",
                                $"SaveRecordingFiles could not resolve ghost snapshot path " +
                                $"{FormatSidecarContext(rec, ghostSnapshotMode)} fileKind=ghost " +
                                $"trajectoryPath='{FormatPathForSidecarLog(precPath)}' " +
                                $"vesselPath='{FormatPathForSidecarLog(vesselPath)}'");
                        }
                    }
                    else
                    {
                        ghostWrite = StageSnapshotUnlessUnchanged(
                            rec.GhostVisualSnapshot, ghostPath, rec.RecordingId, SidecarKind.Ghost, changes);
                        wroteGhostSnapshot = ghostWrite.Change != null;
                    }
                }
                else if (ghostSnapshotMode == GhostSnapshotMode.AliasVessel &&
                    !string.IsNullOrEmpty(ghostPath) &&
                    File.Exists(ghostPath))
                {
                    changes.Add(SidecarFileCommitBatch.RetainedDelete(
                        ghostPath, rec.RecordingId, SidecarKind.Ghost));
                    deletedStaleGhostSnapshot = true;
                }

                SidecarFileCommitBatch.Apply(changes, () => RecordingStore.SuppressLogging);

                // Memory now holds exactly the bytes just written. A kind not written this
                // time keeps its hash: its head is still the file memory last wrote or read.
                rec.PrecHash = precChange.StagedHash;
                if (vesselWrite != null)
                {
                    rec.VesselSnapshotHash = vesselWrite.LandedHash(vesselPath);
                    rec.VesselSnapshotGivenAway = false;
                }
                else if (clearGivenAwayVesselSnapshot)
                {
                    // Memory holds no vessel snapshot and the head file is gone: the save
                    // names none either.
                    rec.VesselSnapshotHash = null;
                    rec.VesselSnapshotGivenAway = false;
                    if (!RecordingStore.SuppressLogging)
                    {
                        ParsekLog.Info("RecordingStore",
                            $"SaveRecordingFiles: given-away vessel snapshot dropped {FormatSidecarContext(rec, ghostSnapshotMode)} " +
                            $"deletedFile={deletedGivenAwayVesselSnapshot} " +
                            $"vesselPath='{FormatPathForSidecarLog(vesselPath)}'");
                    }
                }
                if (ghostWrite != null)
                    rec.GhostSnapshotHash = ghostWrite.LandedHash(ghostPath);
                else if (deletedStaleGhostSnapshot)
                    rec.GhostSnapshotHash = null;

                // Phase 1 smoothing pipeline (design doc §17.3.1, §18 row 1).
                // Persist .pann AFTER the trajectory commit batch applies
                // — HR-9 mandates that a regenerable-cache write failure must
                // never roll back the .prec write. PersistAfterCommit catches
                // IO failures internally and logs Warn; the next load will
                // recompute. HR-1: .prec is never touched by SmoothingPipeline.
                string pannRelativePath = RecordingPaths.BuildAnnotationsRelativePath(rec.RecordingId);
                if (!string.IsNullOrEmpty(pannRelativePath))
                {
                    string pannPath = RecordingPaths.ResolveSaveScopedPath(pannRelativePath);
                    if (!string.IsNullOrEmpty(pannPath))
                        Parsek.Rendering.SmoothingPipeline.PersistAfterCommit(rec, pannPath);
                }

                ReadableMirrorReconcileSummary mirrorSummary =
                    ReconcileReadableSidecarMirrors(rec, precPath, vesselPath, ghostPath, ghostSnapshotMode,
                        dropVesselMirror: clearGivenAwayVesselSnapshot, recordingBeingWritten: true,
                        vesselWrite: vesselWrite, ghostWrite: ghostWrite);
                if (mirrorSummary.Failed && !RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"SaveRecordingFiles: readable sidecar mirror reconcile failed for {rec.RecordingId}: {mirrorSummary.FailureReason}");
                }

                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Verbose("RecordingStore",
                        $"SaveRecordingFiles: id={rec.RecordingId} trajectoryEncoding={GetTrajectorySidecarEncodingLabel(rec.RecordingFormatVersion)} " +
                        $"snapshotEncoding={SnapshotSidecarCodec.CurrentEncodingLabel} " +
                        $"snapshotCompression={SnapshotSidecarCodec.CurrentCompressionLevelLabel} " +
                        $"ghostSnapshotMode={ghostSnapshotMode} " +
                        $"wroteVessel={wroteVesselSnapshot} wroteGhost={wroteGhostSnapshot} " +
                        $"unchangedVessel={vesselWrite != null && !wroteVesselSnapshot} " +
                        $"unchangedGhost={ghostWrite != null && !wroteGhostSnapshot} " +
                        $"deletedStaleGhost={deletedStaleGhostSnapshot} " +
                        $"readableMirrorsEnabled={mirrorSummary.Enabled} " +
                        $"wroteReadableTrajectory={mirrorSummary.WroteTrajectory} " +
                        $"wroteReadableVessel={mirrorSummary.WroteVessel} " +
                        $"readableVesselSource={mirrorSummary.VesselSource ?? "None"} " +
                        $"wroteReadableGhost={mirrorSummary.WroteGhost} " +
                        $"readableGhostSource={mirrorSummary.GhostSource ?? "None"} " +
                        $"unchangedReadableVessel={mirrorSummary.UnchangedVessel} " +
                        $"unchangedReadableGhost={mirrorSummary.UnchangedGhost} " +
                        $"deletedReadableTrajectory={mirrorSummary.DeletedTrajectory} " +
                        $"deletedReadableVessel={mirrorSummary.DeletedVessel} " +
                        $"deletedReadableGhost={mirrorSummary.DeletedGhost}" +
                        (mirrorSummary.Failed ? " readableMirrorReconcileFailed=True" : ""));
                }

                rec.FilesDirty = false;
                // An epoch-advancing write satisfies a pending advance left by an
                // out-of-band flush; a non-advancing write leaves it for the next OnSave.
                if (incrementEpoch)
                    rec.SidecarEpochAdvancePending = false;
                return true;
            }
            catch (Exception ex)
            {
                SidecarFileCommitBatch.CleanupStagedArtifacts(changes, () => RecordingStore.SuppressLogging);
                // Keep .sfs metadata authoritative if the sidecar write set did not
                // complete after an OnSave-triggered epoch bump.
                rec.SidecarEpoch = originalSidecarEpoch;
                rec.GhostSnapshotMode = originalGhostSnapshotMode;
                string failureContext = FormatSidecarContext(rec, rec.GhostSnapshotMode);
                if (!RecordingStore.SuppressLogging)
                {
                    ParsekLog.Error("RecordingStore",
                        $"SaveRecordingFiles failed: {failureContext} " +
                        $"incrementEpoch={incrementEpoch} stagedFiles={changes.Count} " +
                        $"trajectoryPath='{FormatPathForSidecarLog(precPath)}' " +
                        $"vesselPath='{FormatPathForSidecarLog(vesselPath)}' " +
                        $"ghostPath='{FormatPathForSidecarLog(ghostPath)}' " +
                        $"ex={FormatExceptionForSidecarLog(ex)}");
                }
                return false;
            }
        }

        /// <summary>One snapshot of a recording write: a staged change, or nothing to write because
        /// the file already holds this snapshot (<see cref="SnapshotHeadMemo"/>).</summary>
        private sealed class SnapshotHeadWrite
        {
            public SidecarFileCommitBatch.StagedChange Change;
            public string UnchangedFileHash;
            public string PayloadHash;
            public int PayloadLength;

            /// <summary>The hash of the file once the batch is applied; remembers a write.</summary>
            public string LandedHash(string path)
            {
                if (Change == null)
                    return UnchangedFileHash;
                SnapshotHeadMemo.Remember(path, PayloadHash, PayloadLength, Change.StagedHash);
                return Change.StagedHash;
            }
        }

        private static SnapshotHeadWrite StageSnapshotUnlessUnchanged(
            ConfigNode snapshot, string path, string recordingId, SidecarKind kind,
            List<SidecarFileCommitBatch.StagedChange> changes)
        {
            byte[] payload = SnapshotSidecarCodec.SerializeWrappedPayload(snapshot);
            var write = new SnapshotHeadWrite
            {
                PayloadHash = SidecarContentHash.Compute(payload),
                PayloadLength = payload.Length,
            };
            if (SnapshotHeadMemo.Holds(path, write.PayloadHash, write.PayloadLength, out write.UnchangedFileHash))
                return write;
            write.Change = SidecarFileCommitBatch.StageRetainedWrite(
                staged => SnapshotSidecarCodec.WritePayload(staged, payload), path, recordingId, kind);
            changes.Add(write.Change);
            return write;
        }

        private static ReadableMirrorReconcileSummary ReconcileReadableSidecarMirrors(
            Recording rec, string precPath, string vesselPath, string ghostPath, GhostSnapshotMode ghostSnapshotMode,
            bool dropVesselMirror = false, bool recordingBeingWritten = false,
            SnapshotHeadWrite vesselWrite = null, SnapshotHeadWrite ghostWrite = null)
        {
            var summary = new ReadableMirrorReconcileSummary
            {
                Enabled = ShouldWriteReadableSidecarMirrors()
            };
            var changes = new List<SidecarFileCommitBatch.StagedChange>();
            var landed = new List<Action>();
            bool wroteTrajectory = false;
            bool wroteVessel = false;
            bool wroteGhost = false;
            bool deletedTrajectory = false;
            bool deletedVessel = false;
            bool deletedGhost = false;

            string readablePrecPath = GetReadableMirrorPath(precPath);
            string readableVesselPath = GetReadableMirrorPath(vesselPath);
            string readableGhostPath = GetReadableMirrorPath(ghostPath);

            try
            {
                if (summary.Enabled)
                {
                    changes.Add(SidecarFileCommitBatch.StageWrite(
                        path => WriteReadableTrajectoryMirror(path, rec, rec.SidecarEpoch, recordingBeingWritten),
                        readablePrecPath));
                    wroteTrajectory = true;

                    if (rec.VesselSnapshot != null)
                    {
                        wroteVessel = StageSnapshotMirrorUnlessUnchanged(
                            () => rec.VesselSnapshot, readableVesselPath,
                            vesselWrite?.PayloadHash, vesselWrite?.PayloadLength ?? 0, changes, landed);
                        summary.UnchangedVessel = !wroteVessel;
                        summary.VesselSource = "InMemory";
                    }
                    else if (dropVesselMirror)
                    {
                        // The vessel sidecar was given away and deleted: so is its mirror.
                        if (!string.IsNullOrEmpty(readableVesselPath) && File.Exists(readableVesselPath))
                        {
                            changes.Add(new SidecarFileCommitBatch.StagedChange
                            {
                                FinalPath = readableVesselPath,
                                DeleteExisting = true
                            });
                            deletedVessel = true;
                        }
                    }
                    else
                    {
                        // Memory holds no snapshot, the file does: its copy is current while
                        // the file is the one the copy was made from.
                        SidecarVerifiedStamps.FileState source = SidecarVerifiedStamps.ReadFileState(vesselPath);
                        if (source.Exists)
                        {
                            wroteVessel = StageSnapshotMirrorUnlessUnchanged(
                                () => LoadSnapshotSidecarForReadableMirror(vesselPath), readableVesselPath,
                                "file:" + source.WriteTicksUtc.ToString(CultureInfo.InvariantCulture)
                                    + ":" + source.Length.ToString(CultureInfo.InvariantCulture),
                                0, changes, landed);
                            summary.UnchangedVessel = !wroteVessel;
                            summary.VesselSource = "AuthoritativeSidecar";
                        }
                    }

                    if (ghostSnapshotMode == GhostSnapshotMode.Separate && rec.GhostVisualSnapshot != null)
                    {
                        wroteGhost = StageSnapshotMirrorUnlessUnchanged(
                            () => rec.GhostVisualSnapshot, readableGhostPath,
                            ghostWrite?.PayloadHash, ghostWrite?.PayloadLength ?? 0, changes, landed);
                        summary.UnchangedGhost = !wroteGhost;
                        summary.GhostSource = "InMemory";
                    }
                    else if (ghostSnapshotMode == GhostSnapshotMode.AliasVessel &&
                             !string.IsNullOrEmpty(readableGhostPath) &&
                             File.Exists(readableGhostPath))
                    {
                        changes.Add(new SidecarFileCommitBatch.StagedChange
                        {
                            FinalPath = readableGhostPath,
                            DeleteExisting = true
                        });
                        deletedGhost = true;
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(readablePrecPath) && File.Exists(readablePrecPath))
                    {
                        changes.Add(new SidecarFileCommitBatch.StagedChange
                        {
                            FinalPath = readablePrecPath,
                            DeleteExisting = true
                        });
                        deletedTrajectory = true;
                    }

                    if (!string.IsNullOrEmpty(readableVesselPath) && File.Exists(readableVesselPath))
                    {
                        changes.Add(new SidecarFileCommitBatch.StagedChange
                        {
                            FinalPath = readableVesselPath,
                            DeleteExisting = true
                        });
                        deletedVessel = true;
                    }

                    if (!string.IsNullOrEmpty(readableGhostPath) && File.Exists(readableGhostPath))
                    {
                        changes.Add(new SidecarFileCommitBatch.StagedChange
                        {
                            FinalPath = readableGhostPath,
                            DeleteExisting = true
                        });
                        deletedGhost = true;
                    }
                }

                SidecarFileCommitBatch.Apply(changes, () => RecordingStore.SuppressLogging);
                foreach (Action remember in landed)
                    remember();
                summary.WroteTrajectory = wroteTrajectory;
                summary.WroteVessel = wroteVessel;
                summary.WroteGhost = wroteGhost;
                summary.DeletedTrajectory = deletedTrajectory;
                summary.DeletedVessel = deletedVessel;
                summary.DeletedGhost = deletedGhost;
            }
            catch (Exception ex)
            {
                SidecarFileCommitBatch.CleanupStagedArtifacts(changes, () => RecordingStore.SuppressLogging);
                InvalidateReadableMirrorFinalFiles(changes);
                summary.Failed = true;
                summary.FailureReason = ex.Message;
                summary.WroteTrajectory = false;
                summary.WroteVessel = false;
                summary.WroteGhost = false;
                summary.UnchangedVessel = false;
                summary.UnchangedGhost = false;
                summary.DeletedTrajectory = false;
                summary.DeletedVessel = false;
                summary.DeletedGhost = false;
                summary.VesselSource = null;
                summary.GhostSource = null;
            }

            return summary;
        }

        /// <summary>
        /// Stages a snapshot's readable copy, or leaves it alone when this process last wrote it
        /// from the same snapshot and nothing touched it since. Returns whether it is written.
        /// <paramref name="contentKey"/> null: not known, always written.
        /// </summary>
        private static bool StageSnapshotMirrorUnlessUnchanged(
            Func<ConfigNode> snapshot, string mirrorPath, string contentKey, int contentLength,
            List<SidecarFileCommitBatch.StagedChange> changes, List<Action> landed)
        {
            if (contentKey != null && SnapshotHeadMemo.Holds(mirrorPath, contentKey, contentLength, out _))
                return false;
            ConfigNode node = snapshot();
            changes.Add(SidecarFileCommitBatch.StageWrite(
                path => ReadableMirrorWriter.Write(path, text => text.ContentsOf(node)), mirrorPath));
            if (contentKey != null)
                landed.Add(() => SnapshotHeadMemo.Remember(mirrorPath, contentKey, contentLength, contentKey));
            return true;
        }

        internal static bool ShouldWriteReadableSidecarMirrors()
        {
            if (WriteReadableSidecarMirrorsOverrideForTesting.HasValue)
                return WriteReadableSidecarMirrorsOverrideForTesting.Value;

            var settings = ParsekSettings.Current;
            return settings == null || settings.writeReadableSidecarMirrors;
        }

        internal static string FormatSidecarContext(Recording rec)
        {
            return FormatSidecarContext(
                rec,
                rec != null ? rec.GhostSnapshotMode : GhostSnapshotMode.Unspecified);
        }

        internal static string FormatSidecarContext(Recording rec, GhostSnapshotMode ghostSnapshotMode)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "id={0} saveFolder='{1}' epoch={2} ghostSnapshotMode={3}",
                rec == null || string.IsNullOrEmpty(rec.RecordingId) ? "<null>" : rec.RecordingId,
                SafeSaveFolderForSidecarLog(),
                rec != null ? rec.SidecarEpoch : 0,
                ghostSnapshotMode);
        }

        internal static string FormatPathForSidecarLog(string path)
        {
            return string.IsNullOrEmpty(path) ? "<null>" : path;
        }

        internal static string FormatExceptionForSidecarLog(Exception ex)
        {
            if (ex == null)
                return "<none>";

            return ex.GetType().Name + ":" + (ex.Message ?? string.Empty);
        }

        internal static string SafeSaveFolderForSidecarLog()
        {
            try
            {
                return string.IsNullOrEmpty(HighLogic.SaveFolder) ? "<null>" : HighLogic.SaveFolder;
            }
            catch (Exception ex)
            {
                return "<error:" + ex.GetType().Name + ">";
            }
        }

        /// <param name="path">The file to write.</param>
        /// <param name="rec">The recording.</param>
        /// <param name="sidecarEpoch">The epoch of the trajectory file this is the copy of.</param>
        /// <param name="keepPointText">Keep the text of the points for the next copy. For a
        /// recording being written now, not for a pass over every recording.</param>
        internal static void WriteReadableTrajectoryMirror(
            string path, Recording rec, int sidecarEpoch, bool keepPointText)
        {
            var ic = CultureInfo.InvariantCulture;
            var header = new ConfigNode("PARSEK_RECORDING");
            header.AddValue("version", (rec?.RecordingFormatVersion ?? 0).ToString(ic));
            header.AddValue("recordingSchemaGeneration",
                (rec?.RecordingSchemaGeneration ?? RecordingStore.CurrentRecordingSchemaGeneration).ToString(ic));
            if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                header.AddValue("recordingId", rec.RecordingId);
            header.AddValue("sidecarEpoch", sidecarEpoch.ToString(ic));

            TrajectoryPointTextCache.Entry kept = keepPointText ? TrajectoryPointTextCache.For(rec?.RecordingId) : null;
            ReadableMirrorWriter.Write(path,
                text => TrajectoryTextSidecarCodec.WriteTrajectoryText(text, header, rec, kept));
            if (keepPointText)
                TrajectoryPointTextCache.Trim();
        }

        private static ConfigNode LoadSnapshotSidecarForReadableMirror(string authoritativePath)
        {
            if (string.IsNullOrEmpty(authoritativePath) || !File.Exists(authoritativePath))
                return null;

            if (!SnapshotSidecarCodec.TryLoad(authoritativePath, out ConfigNode node, out SnapshotSidecarProbe probe))
            {
                throw new InvalidOperationException(
                    $"failed to load authoritative snapshot sidecar '{Path.GetFileName(authoritativePath)}' for readable mirror");
            }

            if (!probe.Supported)
            {
                throw new InvalidOperationException(
                    $"unsupported authoritative snapshot sidecar '{Path.GetFileName(authoritativePath)}' for readable mirror");
            }

            return node;
        }

        private static void InvalidateReadableMirrorFinalFiles(IEnumerable<SidecarFileCommitBatch.StagedChange> changes)
        {
            if (changes == null)
                return;

            foreach (var change in changes)
            {
                string finalPath = change != null ? change.FinalPath : null;
                if (string.IsNullOrEmpty(finalPath) || !File.Exists(finalPath))
                    continue;

                if (!SidecarFileCommitBatch.TryDeleteUnretained(
                        finalPath, () => RecordingStore.SuppressLogging, out string failure)
                    && !RecordingStore.SuppressLogging)
                {
                    ParsekLog.Warn("RecordingStore",
                        $"Readable sidecar mirror invalidate failed for {Path.GetFileName(finalPath)}: {failure}");
                }
            }
        }

        internal static string GetReadableMirrorPath(string authoritativePath)
        {
            return string.IsNullOrEmpty(authoritativePath) ? null : authoritativePath + ".txt";
        }

        /// <summary>
        /// Pure: whether <paramref name="fileName"/> is the name <see cref="GetReadableMirrorPath"/>
        /// gives a hashed head (<c>&lt;id&gt;.prec</c>, <c>&lt;id&gt;_vessel.craft</c>,
        /// <c>&lt;id&gt;_ghost.craft</c>) for a non-empty id. Ordinal like the writer, so another
        /// spelling is not a mirror. A mirror is derived from its head and never read back.
        /// </summary>
        internal static bool IsReadableMirrorFileName(string fileName)
        {
            return IsReadableMirrorOf(fileName, SidecarKind.Prec)
                || IsReadableMirrorOf(fileName, SidecarKind.Vessel)
                || IsReadableMirrorOf(fileName, SidecarKind.Ghost);
        }

        private static bool IsReadableMirrorOf(string fileName, SidecarKind kind)
        {
            string mirrorSuffix = GetReadableMirrorPath(SidecarVersions.Suffix(kind));
            return !string.IsNullOrEmpty(fileName)
                && fileName.Length > mirrorSuffix.Length
                && fileName.EndsWith(mirrorSuffix, StringComparison.Ordinal);
        }

        internal static bool? WriteReadableSidecarMirrorsOverrideForTesting;
        /// <summary>
        /// Test-only escape hatch: when true, save-time sidecar-currency checks treat
        /// every recording as already-current so in-memory test fixtures can exercise
        /// the metadata-only `ParsekScenario.SaveTreeRecordings` path without first
        /// writing real `.prec` / `.craft` files. Production always leaves this false:
        /// the strict gate is what blocks a metadata save from outliving its sidecars.
        /// </summary>
        internal static bool SkipSidecarCurrencyCheckForTesting;

        // The two test seams above; RecordingStore.ResetForTestingInternal calls this at the
        // point where it used to clear them itself.
        internal static void ResetForTesting()
        {
            SkipSidecarCurrencyCheckForTesting = false;
            WriteReadableSidecarMirrorsOverrideForTesting = null;
            SidecarVerifiedStamps.ResetForTesting();
        }

        internal static bool ConfigNodesEquivalent(ConfigNode expected, ConfigNode actual)
        {
            if (ReferenceEquals(expected, actual))
                return true;
            if (expected == null || actual == null)
                return false;
            if (!string.Equals(expected.name, actual.name, StringComparison.Ordinal))
                return false;
            if (expected.values.Count != actual.values.Count)
                return false;
            if (expected.nodes.Count != actual.nodes.Count)
                return false;

            for (int i = 0; i < expected.values.Count; i++)
            {
                if (!string.Equals(expected.values[i].name, actual.values[i].name, StringComparison.Ordinal) ||
                    !string.Equals(expected.values[i].value, actual.values[i].value, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            for (int i = 0; i < expected.nodes.Count; i++)
            {
                if (!ConfigNodesEquivalent(expected.nodes[i], actual.nodes[i]))
                    return false;
            }

            return true;
        }

        internal static GhostSnapshotMode DetermineGhostSnapshotMode(Recording rec)
        {
            if (rec == null)
                return GhostSnapshotMode.Unspecified;

            if (rec.GhostVisualSnapshot == null)
            {
                return rec.VesselSnapshot != null
                    ? GhostSnapshotMode.AliasVessel
                    : GhostSnapshotMode.Unspecified;
            }

            if (rec.VesselSnapshot == null)
                return GhostSnapshotMode.Separate;

            return ConfigNodesEquivalent(rec.VesselSnapshot, rec.GhostVisualSnapshot)
                ? GhostSnapshotMode.AliasVessel
                : GhostSnapshotMode.Separate;
        }

        internal static GhostSnapshotMode GetExpectedGhostSnapshotMode(Recording rec)
        {
            if (rec == null)
                return GhostSnapshotMode.Unspecified;

            return rec.GhostSnapshotMode != GhostSnapshotMode.Unspecified
                ? rec.GhostSnapshotMode
                : DetermineGhostSnapshotMode(rec);
        }

        internal static GhostSnapshotMode ParseGhostSnapshotMode(string modeValue)
        {
            if (string.IsNullOrEmpty(modeValue))
                return GhostSnapshotMode.Unspecified;

            GhostSnapshotMode parsed;
            if (Enum.TryParse(modeValue, ignoreCase: false, result: out parsed) &&
                Enum.IsDefined(typeof(GhostSnapshotMode), parsed))
            {
                return parsed;
            }

            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("RecordingStore",
                    $"LoadRecordingFiles: invalid ghostSnapshotMode '{modeValue}', treating as Unspecified");
            }
            return GhostSnapshotMode.Unspecified;
        }

        internal static void WriteTrajectorySidecar(string path, Recording rec, int sidecarEpoch)
        {
            if (rec != null)
            {
                // The recording is written in its own layout (TrajectorySidecarBinary.Write
                // dispatches on its number); only the generation is stamped current.
                TrajectorySidecarBinary.EnsureWritableLayout(rec, "WriteTrajectorySidecar");
                rec.RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration;
                RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec,
                    markDirty: false,
                    context: "WriteTrajectorySidecar");
            }

            TrajectorySidecarBinary.Write(path, rec, sidecarEpoch);
        }

        internal static int CountPredictedOrbitSegments(Recording rec, out int predictedCheckpointCount)
        {
            int predictedOrbitSegmentCount = 0;
            predictedCheckpointCount = 0;

            if (rec?.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                {
                    if (rec.OrbitSegments[i].isPredicted)
                        predictedOrbitSegmentCount++;
                }
            }

            if (rec?.TrackSections == null)
                return predictedOrbitSegmentCount;

            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                List<OrbitSegment> checkpoints = rec.TrackSections[i].checkpoints;
                if (checkpoints == null)
                    continue;

                for (int j = 0; j < checkpoints.Count; j++)
                {
                    if (checkpoints[j].isPredicted)
                        predictedCheckpointCount++;
                }
            }

            return predictedOrbitSegmentCount;
        }

        internal static bool TryProbeTrajectorySidecar(string path, out TrajectorySidecarProbe probe)
        {
            return TryProbeTrajectorySidecar(path, out probe, quietOnSuccess: false);
        }

        /// <summary>
        /// Probes a trajectory sidecar. When <paramref name="quietOnSuccess"/> is
        /// true, the routine Verbose summary line on a successful supported probe
        /// is suppressed; Warn lines for unsupported sidecars still fire because
        /// callers always want to see those (corruption, schema drift, a file that is
        /// not a current-format sidecar). Use the quiet form from diagnostic-only preflights that run
        /// many times per save (e.g. trajectory-shrinkage warning).
        /// </summary>
        internal static bool TryProbeTrajectorySidecar(string path, out TrajectorySidecarProbe probe, bool quietOnSuccess)
        {
            probe = default(TrajectorySidecarProbe);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;

            if (TrajectorySidecarBinary.HasBinaryMagic(path))
            {
                bool binaryProbeOk = TrajectorySidecarBinary.TryProbe(path, out probe);
                if (binaryProbeOk && !RecordingStore.SuppressLogging)
                {
                    if (!quietOnSuccess)
                    {
                        ParsekLog.Verbose("RecordingStore",
                            $"TryProbeTrajectorySidecar: encoding={probe.Encoding} magic={probe.MagicTag ?? "<none>"} " +
                            $"version={probe.FormatVersion} generation={probe.SchemaGeneration} " +
                            $"recording={probe.RecordingId} sidecarEpoch={probe.SidecarEpoch}");
                    }
                    if (!probe.Supported)
                    {
                        ParsekLog.Warn("RecordingStore",
                            $"TryProbeTrajectorySidecar: unsupported binary trajectory " +
                            $"reason={probe.FailureReason ?? "unknown"} version={probe.FormatVersion} " +
                            $"generation={probe.SchemaGeneration} magic={probe.MagicTag ?? "<none>"} " +
                            $"for recording={probe.RecordingId ?? "<none>"}");
                    }
                }

                return binaryProbeOk;
            }

            probe = TrajectorySidecarBinary.BuildMagicMismatchProbe();
            if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("RecordingStore",
                    $"TryProbeTrajectorySidecar: unsupported trajectory sidecar " +
                    $"reason={probe.FailureReason} path='{path}'");
            }

            return true;
        }

        internal static void DeserializeTrajectorySidecar(string path, TrajectorySidecarProbe probe, Recording rec)
        {
            if (probe.Encoding == TrajectorySidecarEncoding.BinaryV0)
            {
                TrajectorySidecarBinary.Read(path, rec, probe);
                return;
            }

            throw new InvalidOperationException(
                $"Unsupported trajectory sidecar encoding {probe.Encoding} at '{path}'.");
        }

        /// <summary>
        /// Loads the trajectory sidecar at <paramref name="path"/> into a fresh
        /// <see cref="RecordingTrajectoryPayload"/>, with no <see cref="Recording"/>: the
        /// probe the cold load runs, then <see cref="TrajectorySidecarBinary.Decode"/>.
        /// Returns false, with a null payload, for a missing file, a header that does not
        /// probe, or an unsupported sidecar (the probe Warns for the last, also when
        /// <paramref name="quietProbe"/> silences its routine Verbose line). A supported
        /// probe of another encoding throws, as <see cref="DeserializeTrajectorySidecar"/>
        /// does, and a payload the decoder cannot read throws the reader's exception.
        /// Writes no line of its own: the caller owns the recording id, so the caller
        /// writes the non-monotonic Warn (<see cref="TrajectorySidecarBinary.LogDroppedNonMonotonic"/>)
        /// from <c>payload.Stats</c>.
        /// </summary>
        internal static bool TryLoadTrajectoryPayloadFromPath(
            string path,
            bool quietProbe,
            out RecordingTrajectoryPayload payload,
            out TrajectorySidecarProbe probe)
        {
            payload = null;
            if (!TryProbeTrajectorySidecar(path, out probe, quietOnSuccess: quietProbe)
                || !probe.Supported)
            {
                return false;
            }

            if (probe.Encoding != TrajectorySidecarEncoding.BinaryV0)
            {
                throw new InvalidOperationException(
                    $"Unsupported trajectory sidecar encoding {probe.Encoding} at '{path}'.");
            }

            var decoded = new RecordingTrajectoryPayload();
            TrajectorySidecarBinary.Decode(path, probe, decoded);
            payload = decoded;
            return true;
        }

        internal static bool LoadTrajectorySidecarForTesting(string path, Recording rec)
        {
            TrajectorySidecarProbe probe;
            if (!TryProbeTrajectorySidecar(path, out probe) || !probe.Supported)
                return false;

            DeserializeTrajectorySidecar(path, probe, rec);
            return true;
        }

        internal enum SnapshotSidecarLoadState
        {
            Missing = 0,
            Loaded = 1,
            Invalid = 2,
            Unsupported = 3
        }

        internal struct SnapshotSidecarLoadSummary
        {
            public SnapshotSidecarLoadState VesselState;
            public SnapshotSidecarLoadState GhostState;
            public string FailureReason;
        }

        internal static bool LoadSnapshotSidecarForTesting(string path, out ConfigNode node)
        {
            SnapshotSidecarProbe probe;
            if (!SnapshotSidecarCodec.TryLoad(path, out node, out probe) || !probe.Supported)
                return false;

            return node != null;
        }

        internal static void WriteSnapshotSidecarForTesting(string path, ConfigNode node)
        {
            SnapshotSidecarCodec.Write(path, node);
        }

        internal static string GetTrajectorySidecarEncodingLabel(int recordingFormatVersion)
        {
            return "BinaryV0";
        }

        // Thin duplicate of RecordingStore's config-node writer until codec ownership settles.
        private struct ReadableMirrorReconcileSummary
        {
            public bool Enabled;
            public bool Failed;
            public bool WroteTrajectory;
            public bool WroteVessel;
            public bool WroteGhost;
            public bool UnchangedVessel;
            public bool UnchangedGhost;
            public bool DeletedTrajectory;
            public bool DeletedVessel;
            public bool DeletedGhost;
            public string VesselSource;
            public string GhostSource;
            public string FailureReason;
        }
    }
}
