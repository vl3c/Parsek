using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Derives every file of a state that has no name yet, one small step at a time. The caller takes
    /// as many steps in a frame as it has time for, then asks the source again: its next snapshot says
    /// the names of the files that were kept.
    /// </summary>
    internal sealed class PublicPayloadPass
    {
        private readonly Queue<PublicPayloadJob> waiting = new Queue<PublicPayloadJob>();
        private readonly PublicPayloadFailures failures;
        private readonly Func<PublicFile, string> keep;
        private readonly Stopwatch clock = new Stopwatch();
        private int files, failed, steps;
        private long bytes;
        private double longestMs;
        private bool logged;

        /// <param name="keep"><see cref="IPublicStateSource.Derive"/>.</param>
        internal PublicPayloadPass(PublicState state, PublicPayloadFailures failures, Func<string, double> gravParameterOf,
            Func<PublicFile, string> keep)
        {
            this.failures = failures;
            this.keep = keep;
            foreach (PublicRecording rec in state.Recordings)
            {
                if (rec.PrecName == null)
                    waiting.Enqueue(new PublicTrajectoryJob(rec.Id, rec.PrecHash, rec.ParentAnchored, gravParameterOf));
                if (rec.GhostName == null)
                    waiting.Enqueue(new PublicGhostJob(rec.Id, rec.GhostFromVessel, rec.GhostHash));
            }
        }

        /// <summary>One step; false when every file is derived or has failed.</summary>
        internal bool Step()
        {
            if (waiting.Count == 0)
            {
                LogOnce();
                return false;
            }
            PublicPayloadJob job = waiting.Peek();
            clock.Reset();
            clock.Start();
            bool done = job.Step();
            longestMs = Math.Max(longestMs, clock.Elapsed.TotalMilliseconds);
            steps++;
            if (!done)
                return true;
            waiting.Dequeue();
            string from = PublicPayloadJob.From(job.Source, job.SourceHash);
            if (job.Reason != null)
            {
                failed++;
                failures.Add(job.Id, from, job.Reason, job.CanPass, job.Detail);
                return true;
            }
            string refused = keep(new PublicFile { Id = job.Id, Suffix = job.Suffix, Hash = job.Name, From = from, Bytes = job.Bytes });
            if (refused != null)
            {
                failed++;
                failures.Add(job.Id, from, refused, true, null);
                return true;
            }
            files++;
            bytes += job.Bytes.Length;
            ParsekLog.Verbose(PublicPayloadJob.Tag, string.Format(CultureInfo.InvariantCulture,
                "payload derived: file={0} from={1} bytes={2}",
                RaceFileNames.Payload(job.Id, job.Name, job.Suffix), from, job.Bytes.Length));
            return true;
        }

        private void LogOnce()
        {
            if (logged)
                return;
            logged = true;
            string line = string.Format(CultureInfo.InvariantCulture,
                "payloads derived: files={0} failed={1} bytes={2} steps={3} longestStepMs={4:F1}",
                files, failed, bytes, steps, longestMs);
            // A file that another program holds is tried again every minute.
            if (files > 0)
                ParsekLog.Info(PublicPayloadJob.Tag, line);
            else
                ParsekLog.Verbose(PublicPayloadJob.Tag, line);
        }
    }
}
