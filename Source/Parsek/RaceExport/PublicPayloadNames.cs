using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The names of the files a flight is shared as, by the save's own bytes they are derived from. A
    /// recording that changed names other bytes, so nothing here ever goes stale. Names and no bytes:
    /// a long career's files would take tens of megabytes.
    /// </summary>
    internal sealed class PublicPayloadNames
    {
        private struct Outcome
        {
            internal string Name;
            internal string Failure;
        }

        private readonly Dictionary<string, Outcome> outcomes = new Dictionary<string, Outcome>(StringComparer.Ordinal);

        /// <summary>Null until the file is derived, and for one that could not be.</summary>
        internal string Of(SidecarKind source, string id, string sourceHash)
        {
            Outcome outcome;
            outcomes.TryGetValue(Key(source, id, sourceHash), out outcome);
            return outcome.Name;
        }

        /// <summary>Why the file could not be derived; null when it was, or was not tried.</summary>
        internal string FailureOf(SidecarKind source, string id, string sourceHash)
        {
            Outcome outcome;
            outcomes.TryGetValue(Key(source, id, sourceHash), out outcome);
            return outcome.Failure;
        }

        internal void Derived(SidecarKind source, string id, string sourceHash, string name)
        {
            outcomes[Key(source, id, sourceHash)] = new Outcome { Name = name };
        }

        internal void Failed(SidecarKind source, string id, string sourceHash, string reason)
        {
            outcomes[Key(source, id, sourceHash)] = new Outcome { Failure = reason };
        }

        /// <summary>
        /// Lets the files that failed be tried again. A file that another program holds open for a
        /// moment is read the next time.
        /// </summary>
        internal void ForgetFailures()
        {
            var failed = new List<string>();
            foreach (KeyValuePair<string, Outcome> entry in outcomes)
            {
                if (entry.Value.Failure != null)
                    failed.Add(entry.Key);
            }
            foreach (string key in failed)
                outcomes.Remove(key);
        }

        // An id that may be shared holds no slash.
        private static string Key(SidecarKind source, string id, string sourceHash)
        {
            return source + "/" + id + "/" + sourceHash;
        }
    }
}
