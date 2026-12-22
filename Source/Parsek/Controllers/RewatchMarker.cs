using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>The return point marker's phases (design-mission-rewatch.md 5.2, 6.2, 6.4).</summary>
    internal enum RewatchMarkerPhase
    {
        Unknown,
        Copying,
        Ready,
        Restoring,
        Restored,
        /// <summary>
        /// The recovery gave this return point up (6.4): final, never restored from, never
        /// deleted. A build that does not know the name reads Unknown, which it keeps and
        /// never restores either.
        /// </summary>
        Skipped,
    }

    /// <summary>One file of the save folder as the return point lists it.</summary>
    internal sealed class RewatchFileEntry
    {
        /// <summary>Relative to the save folder, forward slashes.</summary>
        internal string Path;
        internal long Size;
        /// <summary>
        /// Lower-case hex SHA-1, or null. In a listing: the current file's, when it was hashed.
        /// In a marker: the entry digest an older marker carries for every file it copied; a
        /// marker written since the faster entry (design 11.19) carries only the career file's
        /// (<see cref="RewatchRestorePlan.IsCareerFile"/>), and each other file is judged against
        /// its copy byte for byte. Always null for a <c>Backup/</c> name.
        /// </summary>
        internal string Sha1;
        internal bool IsBackupName;
        /// <summary>
        /// Last write time (UTC ticks): of the current file in a listing; in a marker the file's
        /// time when the copy was made (key <c>mtime</c>, additive; 0 when unknown, an older marker).
        /// </summary>
        internal long MTimeUtcTicks;
    }

    /// <summary>
    /// The return point marker (5.2): <c>rewatch-marker.cfg</c> beside the copy, written in
    /// phases so a crash at any point leaves something the recovery (6.4) can read. Pure codec
    /// over ConfigNode; the I/O lives in <c>RewatchReturnPoint</c>.
    /// </summary>
    internal sealed class RewatchMarker
    {
        internal const string NodeName = "REWATCH_MARKER";
        internal const string FileNodeName = "FILE";

        /// <summary>
        /// The recovery rule a marker written by this build is judged by (6.4): the career file says
        /// itself whose world it is, because every save of this build's visit carries
        /// <see cref="RewatchVisitStamp"/> (<see cref="RewatchRecovery.ClassifyCareerFile"/>).
        /// </summary>
        internal const int CurrentRecoveryRule = 4;
        /// <summary>
        /// The builds between 1.0.5 and the stamp: the dates of the listed files alone, because those
        /// builds already kept a save closed until it was put back.
        /// </summary>
        internal const int RecoveryRuleDates = 3;
        /// <summary>
        /// 1.0.5's rule: an unlisted file older than the visit does not count, but that build let a
        /// save load while its put-back was unfinished, so a file only later play makes means skip.
        /// A marker with no key (1.0.4), or with a number this build does not know, also skips on
        /// an old unlisted file.
        /// </summary>
        internal const int RecoveryRule105 = 2;

        internal RewatchMarkerPhase Phase = RewatchMarkerPhase.Unknown;
        internal string SaveFolder;
        internal string ProcessSessionId;
        internal long StartedUtcTicks;
        internal string MissionTreeId;
        /// <summary>Key <c>recoveryRule</c>, additive: set when the return point is made, kept as read after; 0 = absent.</summary>
        internal int RecoveryRule;
        internal readonly List<RewatchFileEntry> Files = new List<RewatchFileEntry>();

        internal ConfigNode ToNode()
        {
            var ic = CultureInfo.InvariantCulture;
            var n = new ConfigNode(NodeName);
            n.AddValue("phase", Phase.ToString());
            n.AddValue("saveFolder", SaveFolder ?? "");
            n.AddValue("processSessionId", ProcessSessionId ?? "");
            n.AddValue("startedUtcTicks", StartedUtcTicks.ToString(ic));
            if (!string.IsNullOrEmpty(MissionTreeId))
                n.AddValue("missionTree", MissionTreeId);
            if (RecoveryRule != 0)
                n.AddValue("recoveryRule", RecoveryRule.ToString(ic));
            for (int i = 0; i < Files.Count; i++)
            {
                RewatchFileEntry f = Files[i];
                if (f == null) continue;
                var fn = new ConfigNode(FileNodeName);
                fn.AddValue("path", f.Path ?? "");
                fn.AddValue("size", f.Size.ToString(ic));
                if (f.IsBackupName)
                    fn.AddValue("backup", "True");
                else
                {
                    if (!string.IsNullOrEmpty(f.Sha1))
                        fn.AddValue("sha1", f.Sha1);
                    if (f.MTimeUtcTicks > 0)
                        fn.AddValue("mtime", f.MTimeUtcTicks.ToString(ic));
                }
                n.AddNode(fn);
            }
            return n;
        }

        /// <summary>Reads a marker node; null when the node is not a marker.</summary>
        internal static RewatchMarker FromNode(ConfigNode n)
        {
            if (n == null)
                return null;
            if (n.name != NodeName)
            {
                ConfigNode inner = n.GetNode(NodeName);
                if (inner == null)
                    return null;
                n = inner;
            }
            var ic = CultureInfo.InvariantCulture;
            var m = new RewatchMarker();
            RewatchMarkerPhase phase;
            string p = n.GetValue("phase");
            m.Phase = !string.IsNullOrEmpty(p) && Enum.TryParse(p, false, out phase) ? phase : RewatchMarkerPhase.Unknown;
            m.SaveFolder = n.GetValue("saveFolder");
            m.ProcessSessionId = n.GetValue("processSessionId");
            long ticks;
            if (long.TryParse(n.GetValue("startedUtcTicks"), NumberStyles.Integer, ic, out ticks))
                m.StartedUtcTicks = ticks;
            m.MissionTreeId = n.GetValue("missionTree");
            int rule;
            if (int.TryParse(n.GetValue("recoveryRule"), NumberStyles.Integer, ic, out rule))
                m.RecoveryRule = rule;
            ConfigNode[] files = n.GetNodes(FileNodeName);
            for (int i = 0; i < files.Length; i++)
            {
                long size;
                long.TryParse(files[i].GetValue("size"), NumberStyles.Integer, ic, out size);
                long mtime;
                if (!long.TryParse(files[i].GetValue("mtime"), NumberStyles.Integer, ic, out mtime) || mtime < 0)
                    mtime = 0;
                string sha = files[i].GetValue("sha1");
                m.Files.Add(new RewatchFileEntry
                {
                    Path = files[i].GetValue("path"),
                    Size = size,
                    Sha1 = string.IsNullOrEmpty(sha) ? null : sha,
                    IsBackupName = string.Equals(files[i].GetValue("backup"), "True", StringComparison.OrdinalIgnoreCase),
                    MTimeUtcTicks = mtime,
                });
            }
            return m;
        }

        /// <summary>Pure: a relative path names a file under the save's <c>Backup/</c> folder.</summary>
        internal static bool IsBackupPath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
                return false;
            string p = relativePath.Replace('\\', '/');
            return p.StartsWith("Backup/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A short digest of the whole listing for the log line (first 8 hex of a SHA-1 over the
        /// sorted entries: path, size, and the file's digest, else its time, else <c>b</c> for a backup name).
        /// </summary>
        internal static string ShortListingDigest(IList<RewatchFileEntry> files)
        {
            var parts = new List<string>();
            if (files != null)
                for (int i = 0; i < files.Count; i++)
                    if (files[i] != null)
                        parts.Add((files[i].Path ?? "") + "|" + files[i].Size.ToString(CultureInfo.InvariantCulture)
                            + "|" + (files[i].Sha1 ?? (files[i].IsBackupName ? "b"
                                : files[i].MTimeUtcTicks.ToString(CultureInfo.InvariantCulture))));
            parts.Sort(StringComparer.Ordinal);
            using (var sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", parts.ToArray())));
                return ToHex(h).Substring(0, 8);
            }
        }

        internal static string ToHex(byte[] bytes)
        {
            if (bytes == null) return "";
            var sb = new System.Text.StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    /// <summary>What the return compare does to the save folder (6.2).</summary>
    internal sealed class RewatchRestorePlan
    {
        /// <summary>The career file: the one file that says which world the folder is. It is put back last.</summary>
        internal const string CareerFileName = "persistent.sfs";

        internal static bool IsCareerFile(string path)
        {
            return string.Equals(Norm(path), CareerFileName, StringComparison.OrdinalIgnoreCase);
        }

        internal readonly List<string> Restore = new List<string>();
        internal readonly List<string> Delete = new List<string>();
        internal readonly List<string> Unchanged = new List<string>();
        internal readonly List<string> BackupMissing = new List<string>();
        /// <summary>
        /// Files the marker does not list whose last write time lies before the visit's start:
        /// never deleted (6.2). A move or a copy made in the visit keeps the old time
        /// (File.Move, File.Copy), but so does a file the visit did not create, and the two
        /// cannot be told apart.
        /// </summary>
        internal readonly List<string> LeftAlone = new List<string>();
        /// <summary>Listed files judged unchanged by size and last write time alone (never hashed).</summary>
        internal int StatOnly;

        /// <summary>
        /// The margin a recorded last write time must lie before the visit's start for size
        /// plus time to stand for the content (6.2): coarser file-system clocks (FAT's 2 s) and
        /// the entry save's own writes fall inside it, so those files are always hashed.
        /// </summary>
        internal static readonly long StatTrustMarginTicks = TimeSpan.FromSeconds(10).Ticks;

        /// <summary>The newest recorded write time size plus time may vouch for, from the marker's start.</summary>
        internal static long StatTrustBefore(long startedUtcTicks)
        {
            if (startedUtcTicks <= StatTrustMarginTicks)
                return long.MinValue;
            return startedUtcTicks - StatTrustMarginTicks;
        }

        /// <summary>
        /// Pure (6.2): the current file still holds the copy's content by its size and last
        /// write time alone. Only for a file the marker recorded with a time that lies before
        /// <paramref name="trustBefore"/> (so any write during the visit, which happens after
        /// the start, gives the file a later time) and whose current size and time are exactly
        /// the recorded ones. A tool that writes a file and then sets its time back is the one
        /// case this cannot see; the game and Parsek never do.
        /// </summary>
        internal static bool IsStatTrusted(RewatchFileEntry m, RewatchFileEntry c, long trustBefore)
        {
            if (m == null || c == null || m.IsBackupName)
                return false;
            if (m.MTimeUtcTicks <= 0 || m.MTimeUtcTicks >= trustBefore)
                return false;
            return c.Size == m.Size && c.MTimeUtcTicks == m.MTimeUtcTicks;
        }

        /// <summary>
        /// Pure (6.2): the current file's content must be checked to decide it: listed, not a
        /// backup name, present with the recorded size, and not vouched for by its size and
        /// time. The check is a hash against an older marker's entry digest, else a byte
        /// comparison with the file's copy (11.19). A missing or resized file is copied back
        /// without a check.
        /// </summary>
        internal static bool NeedsHash(RewatchFileEntry m, RewatchFileEntry c, long trustBefore)
        {
            if (m == null || c == null || m.IsBackupName)
                return false;
            if (c.Size != m.Size)
                return false;
            return !IsStatTrusted(m, c, trustBefore);
        }

        /// <summary>
        /// Pure (6.2): each marker file missing, resized or differing is copied back; a same
        /// file is left alone; a listed <c>Backup/</c> name that is gone is a Warn only; each
        /// current file the marker does not list is deleted when it was last written at or after
        /// <paramref name="visitStartedUtcTicks"/> and left alone when it is older (the default
        /// leaves nothing alone). Paths compare by
        /// <see cref="PathComparerFor"/>.
        /// With <paramref name="trustBefore"/> (the size and time prefilter, 11.16) a current
        /// file that carries no hash is unchanged when <see cref="IsStatTrusted"/> holds; the
        /// default trusts nothing. A file whose content must be decided (present, the recorded
        /// size, not vouched for) is judged by <paramref name="sameContent"/>(marker entry,
        /// current entry), which the I/O layer computes before (a hash against an older
        /// marker's digest, or a byte comparison with the copy, 11.19); null compares the two
        /// entries' hashes, and a missing hash differs from a recorded one. A file the caller
        /// has no answer for must read as different, so it is copied back. A file in
        /// <paramref name="contentRequired"/> (the restore's verify: each file it copied back)
        /// is always judged by its content answer, never vouched for by size and time.
        /// </summary>
        internal static RewatchRestorePlan Compute(IList<RewatchFileEntry> marker, IList<RewatchFileEntry> current,
            long trustBefore = long.MinValue, Func<RewatchFileEntry, RewatchFileEntry, bool> sameContent = null,
            ICollection<string> contentRequired = null, long visitStartedUtcTicks = long.MinValue)
        {
            var plan = new RewatchRestorePlan();
            StringComparer paths = PathComparerFor(marker);
            var cur = new Dictionary<string, RewatchFileEntry>(paths);
            if (current != null)
                for (int i = 0; i < current.Count; i++)
                    if (current[i] != null && !string.IsNullOrEmpty(current[i].Path))
                        cur[Norm(current[i].Path)] = current[i];
            var listed = new HashSet<string>(paths);
            if (marker != null)
            {
                for (int i = 0; i < marker.Count; i++)
                {
                    RewatchFileEntry m = marker[i];
                    if (m == null || string.IsNullOrEmpty(m.Path)) continue;
                    string key = Norm(m.Path);
                    listed.Add(key);
                    RewatchFileEntry c;
                    bool present = cur.TryGetValue(key, out c);
                    if (m.IsBackupName)
                    {
                        if (present) plan.Unchanged.Add(key);
                        else plan.BackupMissing.Add(key);
                        continue;
                    }
                    bool same;
                    if (!present || c.Size != m.Size)
                        same = false;
                    else if (c.Sha1 == null && IsStatTrusted(m, c, trustBefore)
                        && (contentRequired == null || !contentRequired.Contains(key)))
                    {
                        same = true;
                        plan.StatOnly++;
                    }
                    else if (sameContent != null)
                        same = sameContent(m, c);
                    else
                        same = string.Equals(c.Sha1 ?? "", m.Sha1 ?? "", StringComparison.OrdinalIgnoreCase);
                    if (same)
                        plan.Unchanged.Add(key);
                    else
                        plan.Restore.Add(key);
                }
            }
            foreach (var kv in cur)
            {
                if (listed.Contains(kv.Key))
                    continue;
                if (kv.Value.MTimeUtcTicks < visitStartedUtcTicks)
                    plan.LeftAlone.Add(kv.Key);
                else
                    plan.Delete.Add(kv.Key);
            }
            plan.Restore.Sort(StringComparer.OrdinalIgnoreCase);
            plan.Delete.Sort(StringComparer.OrdinalIgnoreCase);
            plan.LeftAlone.Sort(StringComparer.OrdinalIgnoreCase);
            return plan;
        }

        /// <summary>
        /// How paths are matched: case-blind, as Windows names files, unless the listing holds two
        /// names that differ only by capitals (a case-sensitive disk), which must not be mixed up.
        /// </summary>
        internal static StringComparer PathComparerFor(IList<RewatchFileEntry> files)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (files != null)
                for (int i = 0; i < files.Count; i++)
                    if (files[i] != null && !string.IsNullOrEmpty(files[i].Path) && !seen.Add(Norm(files[i].Path)))
                        return StringComparer.Ordinal;
            return StringComparer.OrdinalIgnoreCase;
        }

        internal static string Norm(string p)
        {
            return (p ?? "").Replace('\\', '/').TrimStart('/');
        }

        /// <summary>The first five changed paths for the Warn line.</summary>
        internal string FirstChanged(int max = 5)
        {
            var all = new List<string>();
            all.AddRange(Restore);
            all.AddRange(Delete);
            return First(all, max);
        }

        /// <summary>The first five left-alone paths for the log line.</summary>
        internal string FirstLeftAlone(int max = 5)
        {
            return First(LeftAlone, max);
        }

        private static string First(List<string> all, int max)
        {
            if (all.Count > max) all = all.GetRange(0, max);
            return all.Count == 0 ? "-" : string.Join(",", all.ToArray());
        }
    }

    /// <summary>What the start-up recovery does with one marker directory (6.4).</summary>
    internal enum RewatchRecoveryAction
    {
        /// <summary>A copy with no marker, or a marker in phase Restored: delete both (Verbose).</summary>
        Sweep,
        /// <summary>Phase Copying: the folder holds at most the entry save; delete (Info).</summary>
        SweepCopying,
        /// <summary>
        /// The save folder is gone (renamed, deleted, or its drive is not there): Warn, keep the
        /// copy, which may be the only good one, and give the point up for good.
        /// </summary>
        KeepNoFolder,
        /// <summary>An unfinished visit: put the folder back.</summary>
        Restore,
        /// <summary>The folder changed before the visit started: Warn, keep the copy, give the point up for good.</summary>
        SkipFolderChanged,
        /// <summary>The save was played on after the visit, or may have been: it stays as it is and the copy becomes a save of its own.</summary>
        KeepPlayedOn,
        /// <summary>An earlier start gave this point up: never judged again, only moved aside if it still is not.</summary>
        AlreadySkipped,
        /// <summary>
        /// The marker was written by this process: never restored here (design 6.4 limits the
        /// recovery to another process's marker); the session owns it, and when its restore
        /// failed the next start puts the save back.
        /// </summary>
        LeaveToSession,
        /// <summary>A marker in a phase this build does not know (a newer build's): Warn, keep, never wait for it.</summary>
        KeepUnreadable,
    }

    /// <summary>Whose world the career file of an unfinished visit's save folder is (6.4).</summary>
    internal enum RewatchCareerWorld
    {
        /// <summary>The file cannot say (an older build's marker, or no game in the file): the dates decide.</summary>
        ByDates,
        /// <summary>It is the return point's own: the put-back only has its leftovers to finish.</summary>
        AlreadyBack,
        /// <summary>The visit's rewound world, untouched since.</summary>
        TheVisits,
        /// <summary>Somebody's play, or a new game: never overwritten.</summary>
        PlayedOn,
        /// <summary>1.0.5's own put-back stopped before it was done. That build let the save open all the
        /// same, so there may be play in it: never overwritten, but not called played on either.</summary>
        LeftHalfDone,
    }

    /// <summary>What the career file in the save folder says (6.4), read once per try.</summary>
    internal struct RewatchCareerFacts
    {
        /// <summary>The file holds a game at all: a missing, emptied or zeroed one does not, and no play is in it.</summary>
        internal bool HasGame;
        /// <summary>Its bytes are the return point's.</summary>
        internal bool SameAsCopy;
        /// <summary><see cref="RewatchVisitStamp"/>, 0 when absent.</summary>
        internal long VisitStamp;
        /// <summary>The file's clock and its <c>savedAtUT</c>, NaN when absent.</summary>
        internal double ClockUT;
        internal double SavedAtUT;
    }

    /// <summary>One frame of the recovery's screen message at the main menu (6.4).</summary>
    internal enum RecoveryMessageStep
    {
        /// <summary>No message is pending.</summary>
        Nothing,
        /// <summary>Stock took the post: log it and stop.</summary>
        Posted,
        /// <summary>Stock refused the post (the scene load is still in progress): try next frame.</summary>
        KeepWaiting,
        /// <summary>Refused for the whole bound: log the give-up and stop.</summary>
        GiveUp,
    }

    internal static class RewatchRecovery
    {
        /// <summary>
        /// How many main-menu frames the recovery's screen message is retried. The recovery
        /// runs in the addon's Awake, which KSP's AddonLoader calls synchronously from
        /// SceneManager.sceneLoaded; stock's ScreenMessages refuses every post while its
        /// sceneLoadInProgress flag is set (from the scene request until
        /// GameEvents.onLevelWasLoaded, which HighLogic fires one frame later), so the post
        /// has to wait for a later frame. 600 frames is about 10 s at 60 fps.
        /// </summary>
        internal const int RecoveryMessageMaxFrames = 600;

        /// <summary>
        /// Pure (6.4): after the <paramref name="framesTried"/>-th attempt to post the
        /// recovery's message, whether it was posted, is retried next frame, or is given up.
        /// </summary>
        internal static RecoveryMessageStep DecideRecoveryMessage(bool pending, bool posted, int framesTried)
        {
            if (!pending)
                return RecoveryMessageStep.Nothing;
            if (posted)
                return RecoveryMessageStep.Posted;
            return framesTried >= RecoveryMessageMaxFrames ? RecoveryMessageStep.GiveUp : RecoveryMessageStep.KeepWaiting;
        }

        /// <summary>A save that is not back yet is refused this many times before the last try.</summary>
        internal const int RefusalsBeforeLastTry = 3;
        /// <summary>And for at least this long since the first refusal, so quick clicks do not end the wait.</summary>
        internal const float SecondsBeforeLastTry = 60f;

        /// <summary>
        /// Pure (6.4): this try must end the wait. A file that refuses for good (a rights problem, a
        /// broken disk) must never keep the player out of his save.
        /// </summary>
        internal static bool IsLastTry(int refusals, float secondsSinceFirstRefusal)
        {
            return refusals >= RefusalsBeforeLastTry && secondsSinceFirstRefusal >= SecondsBeforeLastTry;
        }

        /// <summary>Pure (6.4): a scene that runs a loaded save, by its <c>GameScenes</c> name.</summary>
        internal static bool SceneLoadsASave(string destination)
        {
            return destination == "SPACECENTER" || destination == "FLIGHT" || destination == "TRACKSTATION"
                || destination == "EDITOR";
        }

        /// <summary>Pure (6.4): the action for one marker directory.</summary>
        internal static RewatchRecoveryAction Decide(bool markerPresent, RewatchMarkerPhase phase,
            string markerProcessSessionId, string thisProcessSessionId, bool sessionActiveInProcess,
            bool folderExists, bool folderStillTheVisits, RewatchCareerWorld career = RewatchCareerWorld.ByDates)
        {
            if (!markerPresent)
                return RewatchRecoveryAction.Sweep;
            switch (phase)
            {
                case RewatchMarkerPhase.Restored:
                    return RewatchRecoveryAction.Sweep;
                case RewatchMarkerPhase.Skipped:
                    return RewatchRecoveryAction.AlreadySkipped;
                case RewatchMarkerPhase.Copying:
                    if (sessionActiveInProcess && string.Equals(markerProcessSessionId, thisProcessSessionId, StringComparison.Ordinal))
                        return RewatchRecoveryAction.LeaveToSession;
                    return RewatchRecoveryAction.SweepCopying;
                case RewatchMarkerPhase.Ready:
                case RewatchMarkerPhase.Restoring:
                    // A marker this process wrote is never restored at its own main menu, session
                    // running or not: the session either put the folder back (the marker is then
                    // gone) or could not, and then refused every load of the folder, so whatever
                    // the folder holds since is not a visit this recovery may undo in-process.
                    if (string.Equals(markerProcessSessionId, thisProcessSessionId, StringComparison.Ordinal))
                        return RewatchRecoveryAction.LeaveToSession;
                    if (!folderExists)
                        return RewatchRecoveryAction.KeepNoFolder;
                    if (career == RewatchCareerWorld.PlayedOn || career == RewatchCareerWorld.LeftHalfDone)
                        return RewatchRecoveryAction.KeepPlayedOn;
                    if (career != RewatchCareerWorld.ByDates)
                        return RewatchRecoveryAction.Restore;
                    return folderStillTheVisits ? RewatchRecoveryAction.Restore : RewatchRecoveryAction.SkipFolderChanged;
                default:
                    return RewatchRecoveryAction.KeepUnreadable;
            }
        }

        /// <summary>A clock this far from <c>savedAtUT</c> was moved by play. Parsek writes both with the
        /// same digits, and stock's Space Center clock runs from its first tick (0.02 s).</summary>
        internal const double ClockToleranceSeconds = 0.01;

        /// <summary>
        /// Pure (6.4): whose world the career file is. For a marker of this build the file must say
        /// that it is the visit's: its stamp, and a clock nobody moved since (stock carries the
        /// PARSEK node along unread while Parsek is not installed, so only the clock goes on). A
        /// file without the stamp is later play, an older build's, or a new game. When in doubt it
        /// is the player's: overwriting is final, a second save beside it is not. An older
        /// marker's files carry no stamp: there a clock past <c>savedAtUT</c> means play, and
        /// a career file that is not the return point's behind a <c>Restoring</c> marker of
        /// 1.0.5 or older, which let the save open after a refused put-back, may hold some; else
        /// the dates decide, and the put-back keeps what it replaces (<see cref="MustKeepReplaced"/>).
        /// </summary>
        internal static RewatchCareerWorld ClassifyCareerFile(RewatchCareerFacts f, int recoveryRule,
            RewatchMarkerPhase phase, long startedUtcTicks)
        {
            if (!f.HasGame && !f.SameAsCopy)
                return RewatchCareerWorld.ByDates;
            bool clockStoodStill = Math.Abs(f.ClockUT - f.SavedAtUT) <= ClockToleranceSeconds;
            if (recoveryRule == RewatchMarker.CurrentRecoveryRule)
            {
                if (f.SameAsCopy)
                    return RewatchCareerWorld.AlreadyBack;
                return f.VisitStamp == startedUtcTicks && clockStoodStill
                    ? RewatchCareerWorld.TheVisits : RewatchCareerWorld.PlayedOn;
            }
            if (f.SameAsCopy)
                return RewatchCareerWorld.ByDates;
            if (f.ClockUT > f.SavedAtUT + ClockToleranceSeconds)
                return RewatchCareerWorld.PlayedOn;
            return phase == RewatchMarkerPhase.Restoring && recoveryRule != RewatchMarker.RecoveryRuleDates
                ? RewatchCareerWorld.LeftHalfDone : RewatchCareerWorld.ByDates;
        }

        /// <summary>
        /// Pure (6.4): the put-back may go over somebody's play without knowing it, so the save folder
        /// is first kept as a save (<see cref="RewatchOwnSave.KeepReplaced"/>). True for a game of a
        /// marker that only the dates judged: an older build's file carries nothing that tells a
        /// week of play from the visit's leftover. No game, or the return point's own file: no play.
        /// </summary>
        internal static bool MustKeepReplaced(RewatchRecoveryAction action, RewatchCareerWorld career, RewatchCareerFacts f)
        {
            return action == RewatchRecoveryAction.Restore && career == RewatchCareerWorld.ByDates && f.HasGame && !f.SameAsCopy;
        }

        /// <summary>
        /// Pure (6.4): an unlisted file (path in the save folder) that no visit writes, so the
        /// save was played on after it: a recording's own trajectory file, because nothing
        /// records in a visit and the recordings there before it are listed; or a save in the
        /// folder's root, because quicksaves are refused in a visit. Parsek's own temporary
        /// root saves (<c>parsek_...</c>, the rewind's launch save among them) are no evidence.
        /// </summary>
        internal static bool IsPlayedOnEvidence(string path)
        {
            string p = RewatchRestorePlan.Norm(path);
            int slash = p.LastIndexOf('/');
            string name = p.Substring(slash + 1);
            if (slash < 0)
                return name.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith("parsek_", StringComparison.OrdinalIgnoreCase);
            return string.Equals(p.Substring(0, slash), "Parsek/Recordings", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".prec", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pure (6.4): whether a listed file of the recorded size that could not be read (or whose
        /// copy could not) still holds the entry's content, from its date alone, which needs no
        /// open: the recorded date means yes. With no recorded date (a marker older than the
        /// key) a date before the visit means yes. The restore reads the file again before it
        /// trusts this near the visit's start, so a wrong yes is found there.
        /// </summary>
        internal static bool IsUnreadableFileUnchanged(RewatchFileEntry m, RewatchFileEntry c, long startedUtcTicks)
        {
            if (m == null || c == null || m.Size != c.Size)
                return false;
            return m.MTimeUtcTicks > 0 ? c.MTimeUtcTicks == m.MTimeUtcTicks : c.MTimeUtcTicks < startedUtcTicks;
        }

        /// <summary>
        /// Pure (6.4): the file has exactly the size and date recorded at the entry. When its bytes
        /// are other ones all the same, the file or its copy was damaged (a power loss keeps a
        /// file's entry and loses its data): nobody changed it before the visit.
        /// </summary>
        internal static bool HasRecordedSizeAndDate(RewatchFileEntry m, RewatchFileEntry c)
        {
            return m != null && c != null && m.MTimeUtcTicks > 0
                && c.Size == m.Size && c.MTimeUtcTicks == m.MTimeUtcTicks;
        }

        /// <summary>
        /// Pure (6.4): the folder is still the visit's when every LISTED file the plan would put
        /// back (resized or with other content) was last written at or after the visit started.
        /// A missing file carries no time and does not count against it. A file the marker does
        /// not list never counts either: one with an older time is left alone by the restore, and
        /// the visit itself makes such files (a moved or copied file keeps its old time). Asked
        /// only when the career file cannot say it (<see cref="ClassifyCareerFile"/>). A marker of
        /// 1.0.5 or older is judged more strictly, because that build let the save load
        /// while the marker still stood, and the player may have gone on playing it since: a file
        /// only play after the visit makes (<see cref="IsPlayedOnEvidence"/>) means no, and for
        /// a marker of 1.0.4, or of a build this one does not know, so does an old unlisted file, on
        /// which 1.0.4 skipped without a trace. This build's marker asks for that evidence too: its
        /// career file should have spoken for itself.
        /// </summary>
        internal static bool IsFolderStillTheVisits(RewatchRestorePlan plan, IList<RewatchFileEntry> current,
            long startedUtcTicks, int recoveryRule)
        {
            if (plan == null)
                return false;
            if (recoveryRule != RewatchMarker.RecoveryRuleDates && plan.Delete.Exists(IsPlayedOnEvidence))
                return false;
            bool countsOldExtras = recoveryRule != RewatchMarker.RecoveryRule105
                && recoveryRule != RewatchMarker.RecoveryRuleDates && recoveryRule != RewatchMarker.CurrentRecoveryRule;
            if (countsOldExtras && plan.LeftAlone.Count > 0)
                return false;
            var cur = new Dictionary<string, RewatchFileEntry>(RewatchRestorePlan.PathComparerFor(current));
            if (current != null)
                for (int i = 0; i < current.Count; i++)
                    if (current[i] != null && !string.IsNullOrEmpty(current[i].Path))
                        cur[RewatchRestorePlan.Norm(current[i].Path)] = current[i];
            for (int i = 0; i < plan.Restore.Count; i++)
            {
                RewatchFileEntry c;
                if (!cur.TryGetValue(plan.Restore[i], out c))
                    continue;
                if (c.MTimeUtcTicks < startedUtcTicks)
                    return false;
            }
            return true;
        }
    }
}
