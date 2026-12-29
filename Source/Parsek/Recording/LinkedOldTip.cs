using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The linked old tip of split rule version 4 (docs/dev/design-split-rule-v4.md 5.4): a
    /// version-4 recording whose ship a later flight flies on, by either link of 5.4: it has a
    /// chain successor (a later piece of its <c>ChainId</c> and branch), or it has an ending
    /// (<see cref="Recording.TerminalStateValue"/>) and a child of its child branch point flies its
    /// ship on (the switch link the commit keeps, <c>TreeCommitService.KeepLiveChildLinks</c>; the
    /// child test is <c>RecordingTree.ChildFliesVesselOn(Recording, Recording)</c>: the same vessel
    /// pid, or a switch continuation segment). Its kept terminal fields are commit evidence, not an
    /// ending, so a reader that takes "has terminal fields" for "is the chain's last piece" reads
    /// it as a chain middle instead (design "5.4 reader audit"): no explosion, touchdown, spawn or
    /// crew ending at its end. A version 1 to 3 recording is never one, so those readers stay as
    /// they are for it. Pure over the rows and naming no type beyond <see cref="Recording"/>, so the
    /// pure ending deciders (predicted crash, touchdown, recovery) can ask it without taking a
    /// dependency on the split rule judgment.
    /// </summary>
    internal static class LinkedOldTip
    {
        /// <summary>The split rule version whose append leaves an old tip (the value of
        /// <c>SplitRuleV4.Version</c>, which is defined from it).</summary>
        internal const int SplitRuleVersion = 4;

        /// <summary>The same rules with the bodies of the running game (<c>SplitRuleV4.VersionOwnBodies</c>).</summary>
        internal const int SplitRuleVersionOwnBodies = 5;

        internal static bool Is(Recording rec, IEnumerable<Recording> rows)
        {
            if (!CanBeOne(rec) || rows == null)
                return false;
            foreach (Recording o in rows)
                if (IsLaterPiece(rec, o) || FliesItsShipOn(rec, o))
                    return true;
            return false;
        }

        /// <summary>The list form, walked by index: the flight flags pass asks it for every committed
        /// recording every frame, and enumerating the interface allocates.</summary>
        internal static bool Is(Recording rec, IReadOnlyList<Recording> rows)
        {
            if (!CanBeOne(rec) || rows == null)
                return false;
            for (int i = 0; i < rows.Count; i++)
                if (IsLaterPiece(rec, rows[i]) || FliesItsShipOn(rec, rows[i]))
                    return true;
            return false;
        }

        /// <summary>A version-4 recording with a chain id, or with an ending and a child branch point.</summary>
        internal static bool CanBeOne(Recording rec)
        {
            return rec != null && (rec.SplitRuleVersion == SplitRuleVersion || rec.SplitRuleVersion == SplitRuleVersionOwnBodies)
                && (!string.IsNullOrEmpty(rec.ChainId) || IsSwitchLinkCandidate(rec));
        }

        /// <summary>The switch-link half's own guard: an ending and a child branch point.</summary>
        internal static bool IsSwitchLinkCandidate(Recording rec)
        {
            return rec != null && rec.TerminalStateValue.HasValue && !string.IsNullOrEmpty(rec.ChildBranchPointId);
        }

        private static bool IsLaterPiece(Recording rec, Recording other)
        {
            return other != null && other != rec && !string.IsNullOrEmpty(rec.ChainId)
                && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                && other.ChainBranch == rec.ChainBranch && other.ChainIndex > rec.ChainIndex;
        }

        /// <summary><paramref name="other"/> starts at <paramref name="rec"/>'s child branch point and
        /// flies its ship on (the flat-list form of <c>RecordingTree.ChildFliesVesselOn</c>: the same
        /// vessel pid, or a switch continuation segment, whose stamp stands for the branch type).</summary>
        private static bool FliesItsShipOn(Recording rec, Recording other)
        {
            return other != null && other != rec && IsSwitchLinkCandidate(rec)
                && string.Equals(other.ParentBranchPointId, rec.ChildBranchPointId, StringComparison.Ordinal)
                && (other.VesselPersistentId == rec.VesselPersistentId
                    || !string.IsNullOrEmpty(other.SwitchSegmentSessionId));
        }
    }
}
