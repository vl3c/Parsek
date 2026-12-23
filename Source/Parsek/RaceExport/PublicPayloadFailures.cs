using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The files that could not be derived or kept, and why, by the save's own bytes they come from.
    /// Those bytes never change under one hash, so a failure that lies in them is final; one that lies
    /// around them is tried again. Each is said once.
    /// </summary>
    internal sealed class PublicPayloadFailures
    {
        private sealed class Failure
        {
            internal string Reason;
            internal bool CanPass;
            /// <summary>To be tried again, so it holds nothing back until it fails anew.</summary>
            internal bool Retried;
        }

        private readonly Dictionary<string, Failure> failures = new Dictionary<string, Failure>(StringComparer.Ordinal);

        /// <summary>Null when the file did not fail, or is to be tried again.</summary>
        internal string Of(string id, string from, out bool canPass)
        {
            Failure failure;
            bool failed = failures.TryGetValue(Key(id, from), out failure) && !failure.Retried;
            canPass = failed && failure.CanPass;
            return failed ? failure.Reason : null;
        }

        internal void Add(string id, string from, string reason, bool canPass, string detail)
        {
            Failure before;
            bool said = failures.TryGetValue(Key(id, from), out before) && before.Reason == reason;
            failures[Key(id, from)] = new Failure { Reason = reason, CanPass = canPass };
            string line = "payload not shared: rec=" + id + " from=" + from + " reason=" + reason + " detail=" + (detail ?? "none");
            if (said)
                ParsekLog.Verbose(PublicPayloadJob.Tag, line + " again");
            else
                ParsekLog.Warn(PublicPayloadJob.Tag, line);
        }

        internal void RetryThoseThatCanPass()
        {
            foreach (Failure failure in failures.Values)
                failure.Retried = failure.CanPass;
        }

        // An id that may be shared holds no slash.
        private static string Key(string id, string from)
        {
            return id + "/" + from;
        }
    }
}
