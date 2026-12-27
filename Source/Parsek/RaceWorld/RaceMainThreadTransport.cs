using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace Parsek
{
    /// <summary>
    /// The transport on the game's own thread, a little each frame (design 15.9). It can choose not to
    /// begin another operation, but nothing bounds the one it is in: a file that a sync program keeps
    /// online is downloaded when it is opened, and the game stands still. So such a file is asked for first
    /// (<see cref="RaceFileCalls.Pin"/>) and opened only when that did not help, within a budget of its own.
    /// </summary>
    internal sealed class RaceMainThreadTransport : IRaceTransport
    {
        private const string Tag = "RaceSync";

        /// <summary>No operation begins in a frame after this much of it.</summary>
        internal const double FrameMs = 8;
        /// <summary>No file kept online is touched in a poll after this much was spent on such files.</summary>
        internal const double PollMs = 50;
        /// <summary>A file that held the game up this long is left alone in the next poll, once.</summary>
        internal const double SlowMs = 250;
        /// <summary>How many polls a sync program gets to bring a file that it was asked to keep here.</summary>
        internal const int PinPolls = 3;
        internal const int ChunkBytes = 256 * 1024;

        /// <summary>When a file that something holds is tried again; after the last one the request fails.</summary>
        private static readonly double[] RetryAfterMs = { 200, 1000, 5000 };

        private sealed class Job
        {
            internal bool IsListing;
            internal bool IsDeletion;
            internal bool IsProof;
            internal bool WithStamps;
            internal int MaxEntries;
            internal RaceCopyRequest Copy;
            internal string SharedFile, LocalFile;
            internal int Tries;
            internal double NotBefore;
            internal int NotBeforePoll;
            /// <summary>Only its name was on this PC when it was last looked at.</summary>
            internal bool Online;
            internal int LookedAt;

            internal Stream Input, Output;
            internal SHA256 Sha;
            /// <summary>Null when the file's proof is known, or nothing is.</summary>
            internal SHA1 NameSha;
            internal int Read;
            internal bool HasPart;
            /// <summary>The name is taken, so nothing is written: the two files are compared.</summary>
            internal bool Compares;
            /// <summary>What is open is the local file that is there already: it stays if it has the right bytes.</summary>
            internal bool ChecksLocal;
            /// <summary>Of the local file, once it was read for the comparison.</summary>
            internal string LocalProof;

            internal bool IsOpen => Input != null;
            internal string Path => Copy.SharedPath;
            internal string PartFile => (Copy.Direction == RaceCopyDirection.ToShared ? SharedFile : LocalFile) + RaceFileNames.PartSuffix;
        }

        /// <summary>
        /// Every shared folder reads as gone, in all sessions of this process: the automation verb
        /// <c>RaceCommand action=offline</c>, and nothing else. The setup screens do not come this way.
        /// </summary>
        internal static bool HeldOffline;

        /// <summary>The clock of the transports opened from now on: a test on a loaded machine would meet
        /// <see cref="SlowMs"/> by chance.</summary>
        internal static Func<double> NowMsForTesting;

        private readonly string sharedRoot;
        private readonly RaceFolder local;
        private readonly RaceFileCalls files;
        private readonly Func<double> nowMs;
        private readonly byte[] buffer = new byte[ChunkBytes];

        private readonly List<Job> jobs = new List<Job>();
        private readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
        private List<RaceArrival> arrivals = new List<RaceArrival>();
        /// <summary>
        /// The poll in which each file was first seen to be kept online, and asked for. Not on its job: a
        /// scene that ends stops every job, and a file whose polls were counted anew then would never be opened.
        /// </summary>
        private readonly Dictionary<string, int> onlineSince = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> restedOnce = new HashSet<string>(StringComparer.Ordinal);
        private int poll;
        private double onlineMs;

        internal RaceMainThreadTransport(string sharedRoot, RaceFolder local, RaceFileCalls files, Func<double> nowMs)
        {
            this.sharedRoot = sharedRoot;
            this.local = local;
            this.files = files;
            this.nowMs = nowMs;
        }

        /// <summary>Null when <paramref name="sharedRoot"/> is not an absolute path that is safe to use. Touches no file.</summary>
        internal static RaceMainThreadTransport Open(string sharedRoot, RaceFolder local)
        {
            if (!RacePathRules.CheckRoot(sharedRoot))
                return null;
            Stopwatch clock = Stopwatch.StartNew();
            return new RaceMainThreadTransport(sharedRoot, local, new RaceFileCalls(), NowMsForTesting ?? (() => clock.Elapsed.TotalMilliseconds));
        }

        public void BeginPoll()
        {
            poll++;
            onlineMs = 0;
        }

        public void RequestListing(string sharedDirectory, int maxEntries, bool withStamps = false)
        {
            Add(new Job { IsListing = true, WithStamps = withStamps, MaxEntries = maxEntries, Copy = new RaceCopyRequest { SharedPath = sharedDirectory } });
        }

        public void RequestCopy(RaceCopyRequest request)
        {
            Add(new Job { Copy = request });
        }

        public void RequestProof(RaceCopyRequest request)
        {
            Add(new Job { IsProof = true, Copy = request });
        }

        public void RequestDeletion(string sharedPath)
        {
            Add(new Job { IsDeletion = true, Copy = new RaceCopyRequest { SharedPath = sharedPath } });
        }

        private void Add(Job job)
        {
            if (!open.Add(KeyOf(job)))
                return;
            string reason;
            if (!RaceFolder.TryResolve(sharedRoot, job.Path, out job.SharedFile, out reason)
                || !job.IsListing && !job.IsDeletion && !job.IsProof && !local.TryResolve(job.Copy.LocalPath, out job.LocalFile, out reason))
                Answer(job, reason);
            else
                jobs.Add(job);
        }

        public void Forget(string sharedPath)
        {
            foreach (Job job in jobs.FindAll(j => j.Path == sharedPath && !IsToShared(j)))
            {
                Close(job);
                jobs.Remove(job);
                open.Remove(KeyOf(job));
            }
        }

        private static bool IsToShared(Job job)
        {
            return !job.IsListing && job.Copy.Direction == RaceCopyDirection.ToShared;
        }

        private static string KeyOf(Job job)
        {
            return (job.IsListing ? "list " : job.IsDeletion ? "delete " : job.IsProof ? "proof " : IsToShared(job) ? "out " : "in ") + job.Path;
        }

        public List<RaceArrival> Drain()
        {
            List<RaceArrival> done = arrivals;
            arrivals = new List<RaceArrival>();
            return done;
        }

        public bool HasWork => arrivals.Count > 0 || jobs.Exists(j => j.NotBeforePoll <= poll && (!j.Online || MayTouchOnline(j)));

        /// <summary>
        /// A file kept online is looked at once per poll, and opened when its sync program had its time.
        /// One that is open is read to its end, or it would stay open until the next poll.
        /// </summary>
        private bool MayTouchOnline(Job job)
        {
            return job.IsOpen || job.LookedAt < poll || MayOpenOnline(job);
        }

        private bool MayOpenOnline(Job job)
        {
            return poll - onlineSince[job.Path] >= PinPolls && onlineMs < PollMs;
        }

        public void Step()
        {
            string frozen;
            if (jobs.Count > 0 && !RaceFreeze.WritesAllowed(out frozen))
                FailAll(RaceReadReasons.FrozenPrefix + frozen);
            double start = nowMs(), before = start;
            Job job;
            while ((job = Next(before)) != null)
            {
                bool online = job.Online;
                Work(job);
                double after = nowMs(), took = after - before;
                if (online)
                    onlineMs += took;
                if (took > SlowMs)
                    Rest(job, took);
                before = after;
                if (after - start >= FrameMs)
                    return;
            }
        }

        /// <summary>In the order asked for, and what is on this PC before what is not.</summary>
        private Job Next(double now)
        {
            Job online = null;
            foreach (Job job in jobs)
            {
                if (job.NotBeforePoll > poll || job.NotBefore > now)
                    continue;
                if (!job.Online)
                    return job;
                if (online == null && MayTouchOnline(job))
                    online = job;
            }
            return online;
        }

        private void Rest(Job job, double took)
        {
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "slow: ms={0:F0} file={1}", took, job.Path));
            if (!jobs.Contains(job) || !restedOnce.Add(KeyOf(job)))
                return;
            Close(job);
            job.NotBeforePoll = poll + 2;
        }

        private void Work(Job job)
        {
            try
            {
                // Asked each time, before anything is made: a folder that went away (an unplugged drive) must
                // not come back as an empty one, and everything else that waits for it would fail one by one.
                if (HeldOffline || !Directory.Exists(sharedRoot))
                    FailAll(RaceReadReasons.Offline);
                else if (job.IsListing)
                    List(job);
                else if (job.IsDeletion)
                    Delete(job);
                else if (!job.IsOpen)
                    OpenFiles(job);
                else
                    CopyPart(job);
            }
            catch (Exception ex)
            {
                TryAgain(job, RaceReadReasons.IoPrefix + ex.GetType().Name);
            }
        }

        private void List(Job job)
        {
            string[] names, stamps = null;
            string reason;
            if (job.WithStamps ? RaceFolder.TryListStamped(sharedRoot, job.Path, job.MaxEntries, out names, out stamps, out reason)
                : RaceFolder.TryListNames(sharedRoot, job.Path, job.MaxEntries, out names, out reason))
                Finish(job, null, names, null, stamps);
            else if (reason == RaceReadReasons.NotFound)
                Finish(job, null, new string[0], null, new string[0]);
            else if (reason.StartsWith(RaceReadReasons.IoPrefix, StringComparison.Ordinal))
                TryAgain(job, reason);
            else
                Finish(job, reason);
        }

        private void Delete(Job job)
        {
            if (File.Exists(job.SharedFile))
                File.Delete(job.SharedFile);
            Finish(job, null);
        }

        private void OpenFiles(Job job)
        {
            bool toShared = job.Copy.Direction == RaceCopyDirection.ToShared;
            job.ChecksLocal = !toShared && job.Copy.Proof != null && File.Exists(job.LocalFile);
            if (job.ChecksLocal)
            {
                BeginRead(job, job.LocalFile);
                return;
            }
            int attributes;
            bool isThere = files.TryGetAttributes(job.SharedFile, out attributes);
            if (job.IsProof)
            {
                if (isThere && (attributes & RaceFileCalls.OnlineOnly) == 0)
                    BeginRead(job, job.SharedFile);
                else
                    Finish(job, isThere ? RaceReadReasons.KeptOnline : RaceReadReasons.NotFound);
                return;
            }
            if (isThere && toShared && job.Copy.IfThere == RaceIfThere.Leave)
            {
                Finish(job, RaceReadReasons.AlreadyExists);
                return;
            }
            bool replaces = isThere && toShared && job.Copy.IfThere == RaceIfThere.Replace;
            if (isThere && !replaces && !MayOpen(job, (attributes & RaceFileCalls.OnlineOnly) != 0))
                return;
            if (toShared ? !File.Exists(job.LocalFile) : !isThere)
            {
                Finish(job, RaceReadReasons.NotFound);
                return;
            }
            job.Compares = toShared && isThere && !replaces;
            job.LocalProof = null;
            if (!BeginRead(job, toShared ? job.LocalFile : job.SharedFile) || job.Compares)
                return;
            RaceFolder.MakeDirectories(Path.GetDirectoryName(job.PartFile), null, toShared ? sharedRoot : null);
            job.HasPart = true;
            job.Output = new FileStream(job.PartFile, FileMode.Create, FileAccess.Write, FileShare.None);
        }

        /// <summary>
        /// Whether the shared file is opened now. One that is kept online only is asked for the first time
        /// it is seen so. A job's first look never opens one: until then the job passed for a file that is
        /// here, before those that are and outside the poll's budget.
        /// </summary>
        private bool MayOpen(Job job, bool online)
        {
            bool isKnown = job.Online;
            job.Online = online;
            job.LookedAt = poll;
            if (!online)
                return true;
            if (!onlineSince.ContainsKey(job.Path))
                AskToKeep(job);
            return isKnown && MayOpenOnline(job);
        }

        private void AskToKeep(Job job)
        {
            if (onlineSince.Count == 0)
            {
                ParsekLog.Info(Tag, "files are kept online only, their sync program is asked to keep them on this PC: first=" + job.Path);
                files.Pin(sharedRoot);
            }
            onlineSince.Add(job.Path, poll);
            files.Pin(job.SharedFile);
        }

        private bool BeginRead(Job job, string path)
        {
            double before = nowMs();
            job.Input = files.OpenRead(path);
            if (job.Online && path == job.SharedFile)
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "opened a file kept online: ms={0:F0} file={1}", nowMs() - before, job.Path));
            job.Sha = SHA256.Create();
            job.NameSha = job.LocalProof == null && job.Copy.Proof == null && job.Copy.Name64 != null ? SHA1.Create() : null;
            job.Read = 0;
            if (job.Input.Length <= job.Copy.MaxBytes)
                return true;
            RefuseLength(job);
            return false;
        }

        private void RefuseLength(Job job)
        {
            if (job.ChecksLocal)
                RemoveLocal(job);
            else
                Finish(job, RaceReadReasons.TooLarge);
        }

        /// <summary>The local file does not have the bytes it got its name for. The job goes on with the shared one.</summary>
        private static void RemoveLocal(Job job)
        {
            CloseStreams(job);
            if (!RaceWriteTrail.TryDeleteFile(job.LocalFile))
                throw new IOException();
            ParsekLog.Warn(Tag, "kept file is damaged, it is copied again: file=" + job.Copy.LocalPath);
        }

        private void CopyPart(Job job)
        {
            int got = job.Input.Read(buffer, 0, buffer.Length);
            if (got > 0)
            {
                if (got > job.Copy.MaxBytes - job.Read)
                {
                    RefuseLength(job);
                    return;
                }
                job.Read += got;
                job.Sha.TransformBlock(buffer, 0, got, null, 0);
                job.NameSha?.TransformBlock(buffer, 0, got, null, 0);
                job.Output?.Write(buffer, 0, got);
                // The download was the slow part. Once it is over the rest is like any other file.
                int attributes;
                if (job.Online)
                    job.Online = files.TryGetAttributes(job.SharedFile, out attributes) && (attributes & RaceFileCalls.OnlineOnly) != 0;
                return;
            }

            string proof = RaceHash.EndProof(job.Sha);
            if (job.ChecksLocal && proof != job.Copy.Proof)
                RemoveLocal(job);
            else if (job.ChecksLocal)
                Finish(job, null, null, proof);
            else if (job.LocalProof != null)
            {
                bool same = proof == job.LocalProof;
                Finish(job, same ? null : RaceReadReasons.AlreadyExists, null, same ? proof : null);
            }
            else if (job.Copy.Proof != null && proof != job.Copy.Proof
                || job.NameSha != null && RaceHash.EndName(job.NameSha) != job.Copy.Name64)
                Finish(job, RaceReadReasons.OtherBytes, null, proof);
            else if (job.IsProof)
                Finish(job, null, null, proof);
            else if (job.Compares)
            {
                job.LocalProof = proof;
                int length = job.Read;
                CloseStreams(job);
                BeginRead(job, job.SharedFile);
                if (job.IsOpen && job.Input.Length != length)
                    Finish(job, RaceReadReasons.AlreadyExists);
            }
            else
                GiveName(job, proof);
        }

        private void GiveName(Job job, string proof)
        {
            bool toShared = job.Copy.Direction == RaceCopyDirection.ToShared;
            // A power cut or a drive pulled out after the rename must not leave the name with nothing behind it.
            files.FlushToDisk((FileStream)job.Output);
            CloseStreams(job);
            string taken = !toShared ? job.LocalFile : job.Copy.IfThere == RaceIfThere.Replace ? job.SharedFile : null;
            if (taken != null && !RaceWriteTrail.TryDeleteFile(taken))
                throw new IOException();
            // It fails when the name was taken meanwhile, and the next try then compares.
            File.Move(job.PartFile, toShared ? job.SharedFile : job.LocalFile);
            job.HasPart = false;
            Finish(job, null, null, proof);
        }

        /// <summary>A sync program or a virus scanner holds a file for a moment.</summary>
        private void TryAgain(Job job, string reason)
        {
            Close(job);
            if (job.Tries == RetryAfterMs.Length)
                Finish(job, reason);
            else
                job.NotBefore = nowMs() + RetryAfterMs[job.Tries++];
        }

        private void Finish(Job job, string reason, string[] names = null, string proof = null, string[] stamps = null)
        {
            Close(job);
            jobs.Remove(job);
            Answer(job, reason, names, proof, stamps);
        }

        private void Answer(Job job, string reason, string[] names = null, string proof = null, string[] stamps = null)
        {
            open.Remove(KeyOf(job));
            arrivals.Add(new RaceArrival { SharedPath = job.Path, IsListing = job.IsListing, IsDeletion = job.IsDeletion, IsProof = job.IsProof,
                Reason = reason, Names = names, Stamps = job.WithStamps ? stamps : null, Proof = proof });
        }

        private void FailAll(string reason)
        {
            foreach (Job job in jobs)
            {
                Close(job);
                Answer(job, reason);
            }
            jobs.Clear();
        }

        public void Stop()
        {
            jobs.ForEach(Close);
            jobs.Clear();
            open.Clear();
            arrivals.Clear();
        }

        /// <summary>Lets go of the files. What was written so far is of no use: the copy begins anew.</summary>
        private static void Close(Job job)
        {
            CloseStreams(job);
            if (!job.HasPart)
                return;
            job.HasPart = false;
            RaceWriteTrail.TryDeleteFile(job.PartFile);
        }

        private static void CloseStreams(Job job)
        {
            try
            {
                job.Input?.Dispose();
                job.Output?.Dispose();
            }
            catch (IOException)
            {
                // The last bytes did not fit or the drive is gone; whoever needed them asks again.
            }
            job.Sha?.Dispose();
            job.NameSha?.Dispose();
            job.Input = job.Output = null;
            job.Sha = null;
            job.NameSha = null;
        }
    }
}
