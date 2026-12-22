using System;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// What the Missions window's derived per-tree data (mission views, composition roots,
    /// vessel rows, foreign dock links, journey legs, dock partner text, summary facts) is
    /// built from. The window keeps that data across frames while this key is unchanged and
    /// drops all of it when any part moves:
    ///   - <see cref="StateVersion"/>: committed-list membership (RecordingStore.StateVersion);
    ///   - <see cref="SupersedeVersion"/>: supersede rows (the dock event graph reads them);
    ///   - <see cref="NameVersion"/>: player vessel names (DisplayNames.Version);
    ///   - <see cref="MissionSignature"/>: every mission's tree and name (partner mission names);
    ///   - <see cref="Calendar"/>: the calendar the summary dates are printed in;
    ///   - <see cref="TreesFingerprint"/>: the committed trees' content, which can change with
    ///     no StateVersion step (a trim, a terminal state, a finalized tail).
    /// A committed tree that is also the live flight's active tree grows every sample; its
    /// content is left out of the fingerprint (only its shape counts) and the window rebuilds
    /// that one tree's entries every frame instead (MissionsWindowUI.TreesFingerprint,
    /// MissionsWindowUI.DrawnLiveTree). This file names no recording type, so it stays out of
    /// the type knot the window and the recording model share.
    /// </summary>
    internal struct MissionViewCacheKey : IEquatable<MissionViewCacheKey>
    {
        internal int StateVersion;
        internal int SupersedeVersion;
        internal int NameVersion;
        internal int MissionSignature;
        internal GameCalendar Calendar;
        internal int TreesFingerprint;

        public bool Equals(MissionViewCacheKey other)
            => StateVersion == other.StateVersion
               && SupersedeVersion == other.SupersedeVersion
               && NameVersion == other.NameVersion
               && MissionSignature == other.MissionSignature
               && Calendar.Equals(other.Calendar)
               && TreesFingerprint == other.TreesFingerprint;

        public override bool Equals(object obj) => obj is MissionViewCacheKey k && Equals(k);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + StateVersion;
                h = h * 31 + SupersedeVersion;
                h = h * 31 + NameVersion;
                h = h * 31 + MissionSignature;
                h = h * 31 + Calendar.GetHashCode();
                h = h * 31 + TreesFingerprint;
                return h;
            }
        }
    }

    /// <summary>Pure decisions behind the Missions window's cross-frame view caches (the tree
    /// walks are on MissionsWindowUI).</summary>
    internal static class MissionViewCachePolicy
    {
        /// <summary>
        /// Why the caches drop, for the log line: the names of the parts of the key that moved,
        /// comma separated, "first" before the first key, or null when nothing moved.
        /// </summary>
        internal static string DescribeChange(bool primed, MissionViewCacheKey previous, MissionViewCacheKey current)
        {
            if (!primed)
                return "first";
            if (previous.Equals(current))
                return null;
            var sb = new StringBuilder();
            Append(sb, previous.StateVersion != current.StateVersion, "state-version");
            Append(sb, previous.SupersedeVersion != current.SupersedeVersion, "supersede-version");
            Append(sb, previous.NameVersion != current.NameVersion, "vessel-names");
            Append(sb, previous.MissionSignature != current.MissionSignature, "mission-names");
            Append(sb, !previous.Calendar.Equals(current.Calendar), "calendar");
            Append(sb, previous.TreesFingerprint != current.TreesFingerprint, "tree-content");
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, bool moved, string name)
        {
            if (!moved)
                return;
            if (sb.Length > 0)
                sb.Append(',');
            sb.Append(name);
        }

        /// <summary>The Verbose line logged when the caches drop. Invariant numbers.</summary>
        internal static string FormatResetLine(string reason, MissionViewCacheKey key, int treeCount,
            int cachedTreesDropped, string liveTreeId)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "Missions view caches rebuilt: reason=" + (reason ?? "") +
                " stateVersion=" + key.StateVersion.ToString(ic) +
                " supersedeVersion=" + key.SupersedeVersion.ToString(ic) +
                " nameVersion=" + key.NameVersion.ToString(ic) +
                " trees=" + treeCount.ToString(ic) +
                " dropped=" + cachedTreesDropped.ToString(ic) +
                " liveTree=" + (string.IsNullOrEmpty(liveTreeId) ? "none" : liveTreeId);
        }
    }
}
