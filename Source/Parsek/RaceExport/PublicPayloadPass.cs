using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Derives every file of a state that is not derived yet, one small step at a time. The caller
    /// takes as many steps in a frame as it has time for, then asks the source again: its next
    /// snapshot says the names.
    /// </summary>
    internal sealed class PublicPayloadPass
    {
        internal const string Tag = "RaceExport";

        private readonly Queue<PublicPayloadJob> waiting = new Queue<PublicPayloadJob>();
        private readonly PublicPayloadNames names;
        private readonly Action<PublicPayloadJob> derived;
        private readonly Stopwatch clock = new Stopwatch();
        private int files, failed, steps;
        private long bytes;
        private double longestMs;
        private bool logged;

        /// <param name="derived">Gets every file as soon as it is there, and is the only one who does:
        /// nothing keeps its bytes. Null to have the names alone.</param>
        internal PublicPayloadPass(PublicState state, PublicPayloadNames names, Func<string, double> gravParameterOf,
            Action<PublicPayloadJob> derived)
        {
            this.names = names;
            this.derived = derived;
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
            if (job.Reason != null)
            {
                failed++;
                names.Failed(job.Source, job.Id, job.SourceHash, job.Reason);
                return true;
            }
            files++;
            bytes += job.Bytes.Length;
            names.Derived(job.Source, job.Id, job.SourceHash, job.Name);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "payload derived: file={0} source={1} hash={2} bytes={3}",
                RaceFileNames.Payload(job.Id, job.Name, job.Suffix), job.Source, job.SourceHash, job.Bytes.Length));
            if (derived != null)
                derived(job);
            return true;
        }

        private void LogOnce()
        {
            if (logged)
                return;
            logged = true;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "payloads derived: files={0} failed={1} bytes={2} steps={3} longestStepMs={4:F1}",
                files, failed, bytes, steps, longestMs));
        }
    }
}
