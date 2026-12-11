using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Pure decisions for the active recorder's FOREIGN anchor source: a loaded real vessel
    /// outside the recording's tree (another mission's station) that the final approach is
    /// recorded against as a pid-anchored Relative section
    /// (<see cref="ForeignAnchorSection.IsForeignAnchored"/>). In-tree recording anchors (live
    /// peers and ghosts) always win; a foreign vessel is picked only when none is in range.
    /// The background recorder has no foreign source.
    /// </summary>
    internal static class ForeignAnchorSelection
    {
        internal const string ReasonNoPid = "no-pid";
        internal const string ReasonFocus = "focus-vessel";
        internal const string ReasonBackgroundMember = "background-member";
        internal const string ReasonTreeRecording = "tree-recording";

        /// <summary>
        /// The vessel shape every live anchor candidate needs (the in-tree live scan uses the
        /// same rule): loaded, not the focused vessel, not a Parsek ghost or watch drone, not
        /// debris / EVA / asteroid / flag, and not landed, splashed or on the pad (Relative
        /// mode is for orbital approaches).
        /// </summary>
        internal static bool IsLiveAnchorVesselShapeEligible(
            bool loaded,
            bool isFocusVessel,
            bool isGhostOrDrone,
            VesselType vesselType,
            Vessel.Situations situation)
        {
            if (!loaded || isFocusVessel || isGhostOrDrone)
                return false;
            if (vesselType == VesselType.Debris
                || vesselType == VesselType.EVA
                || vesselType == VesselType.SpaceObject
                || vesselType == VesselType.Flag)
            {
                return false;
            }
            return situation != Vessel.Situations.LANDED
                && situation != Vessel.Situations.SPLASHED
                && situation != Vessel.Situations.PRELAUNCH;
        }

        /// <summary>
        /// Null when a shape-eligible live vessel is foreign to the tree, else the reason it is
        /// not: no pid, the focused vessel, a background member of the tree (keyed by pid, so a
        /// stale entry also refuses), or a tree recording of the same vessel (same pid, launch
        /// guids not conclusively different).
        /// </summary>
        internal static string ClassifyLiveVessel(
            uint vesselPid,
            string vesselGuid,
            uint focusVesselPid,
            ICollection<uint> backgroundMapPids,
            IEnumerable<Recording> treeRecordings)
        {
            if (vesselPid == 0u)
                return ReasonNoPid;
            if (focusVesselPid != 0u && vesselPid == focusVesselPid)
                return ReasonFocus;
            if (backgroundMapPids != null && backgroundMapPids.Contains(vesselPid))
                return ReasonBackgroundMember;
            if (treeRecordings != null)
            {
                foreach (Recording rec in treeRecordings)
                {
                    if (rec == null || rec.VesselPersistentId != vesselPid)
                        continue;
                    if (!VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, vesselGuid))
                        return ReasonTreeRecording;
                }
            }
            return null;
        }

        /// <summary>
        /// Picks the foreign anchor among <paramref name="candidates"/> (all
        /// <see cref="AnchorCandidateSource.ForeignLive"/>) closer than
        /// <paramref name="maxDistanceExclusive"/>: the stock target when it is one of them,
        /// else the current foreign anchor while it stays in range (no flapping between two
        /// stations), else the nearest (ties by lower pid). Returns found=false when
        /// <paramref name="inTreeFound"/> (in-tree anchors always win) or none is in range.
        /// </summary>
        internal static (RecordingAnchorCandidate candidate, double distance, bool found, string rule) Pick(
            bool inTreeFound,
            IReadOnlyList<RecordingAnchorCandidate> candidates,
            Func<RecordingAnchorCandidate, double> distanceTo,
            uint stockTargetPid,
            uint currentForeignPid,
            double maxDistanceExclusive)
        {
            if (inTreeFound || candidates == null || candidates.Count == 0 || distanceTo == null)
                return (default(RecordingAnchorCandidate), double.MaxValue, false, inTreeFound ? "in-tree-wins" : "none");

            RecordingAnchorCandidate nearest = default(RecordingAnchorCandidate);
            double nearestDistance = double.MaxValue;
            bool haveNearest = false;
            RecordingAnchorCandidate target = default(RecordingAnchorCandidate);
            double targetDistance = double.MaxValue;
            bool haveTarget = false;
            RecordingAnchorCandidate current = default(RecordingAnchorCandidate);
            double currentDistance = double.MaxValue;
            bool haveCurrent = false;

            for (int i = 0; i < candidates.Count; i++)
            {
                RecordingAnchorCandidate candidate = candidates[i];
                if (!candidate.IsForeign || candidate.DiagnosticPid == 0u)
                    continue;
                double distance = distanceTo(candidate);
                if (double.IsNaN(distance) || distance >= maxDistanceExclusive)
                    continue;
                if (stockTargetPid != 0u && candidate.DiagnosticPid == stockTargetPid)
                {
                    target = candidate;
                    targetDistance = distance;
                    haveTarget = true;
                }
                if (currentForeignPid != 0u && candidate.DiagnosticPid == currentForeignPid)
                {
                    current = candidate;
                    currentDistance = distance;
                    haveCurrent = true;
                }
                if (!haveNearest
                    || distance < nearestDistance
                    || (distance == nearestDistance && candidate.DiagnosticPid < nearest.DiagnosticPid))
                {
                    nearest = candidate;
                    nearestDistance = distance;
                    haveNearest = true;
                }
            }

            if (haveTarget)
                return (target, targetDistance, true, "stock-target");
            if (haveCurrent)
                return (current, currentDistance, true, "current");
            if (haveNearest)
                return (nearest, nearestDistance, true, "nearest");
            return (default(RecordingAnchorCandidate), double.MaxValue, false, "out-of-range");
        }

        /// <summary>
        /// True when two anchor candidates name the same anchor: two foreign candidates with
        /// the same pid whose launch guids do not conclusively differ, or two recording
        /// candidates with the same recording id. A foreign and a recording candidate never
        /// match.
        /// </summary>
        internal static bool IsSameAnchor(RecordingAnchorCandidate a, RecordingAnchorCandidate b)
        {
            if (a.IsForeign != b.IsForeign)
                return false;
            if (a.IsForeign)
            {
                return a.DiagnosticPid != 0u
                    && a.DiagnosticPid == b.DiagnosticPid
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(a.ForeignGuid, b.ForeignGuid);
            }
            return !string.IsNullOrWhiteSpace(a.RecordingId)
                && string.Equals(a.RecordingId, b.RecordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Writes the anchor identity onto a Relative section: a foreign anchor is named by
        /// pid only (no recording id); a recording anchor by recording id only.
        /// </summary>
        internal static void StampSection(
            ref TrackSection section,
            bool foreign,
            string anchorRecordingId,
            uint foreignPid)
        {
            if (section.referenceFrame != ReferenceFrame.Relative)
                return;
            if (foreign)
            {
                section.anchorRecordingId = null;
                section.anchorVesselId = foreignPid;
            }
            else
            {
                section.anchorRecordingId = anchorRecordingId;
                section.anchorVesselId = 0u;
            }
        }

        internal static string FormatForeignSuffix(RecordingAnchorCandidate candidate)
        {
            if (!candidate.IsForeign)
                return "";
            return " anchorVessel=\"" + (candidate.ForeignName ?? "(unnamed)") + "\""
                + " anchorGuid=" + (candidate.ForeignGuid ?? "(none)");
        }
    }
}
