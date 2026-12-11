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
        internal const string ReasonSameLaunch = "same-launch";
        internal const string ReasonOwnSplitParts = "own-split-parts";
        internal const string ReasonDecoupleCreated = "decouple-created";
        internal const string ReasonSplitPending = "split-pending";

        /// <summary>The most decouple-origin hops <see cref="CameOffOwnDecouple"/> walks.</summary>
        internal const int MaxDecoupleOriginHops = 64;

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
        /// not. A vessel that came off this flight's own vessel (a stage that just decoupled,
        /// a piece that just undocked) is never foreign, whatever order the split bookkeeping
        /// and the anchor scan run in: until the split branch is created it is in neither the
        /// background map nor the tree, so three structural signals and two event signals
        /// refuse it. In order: no pid; the focused vessel; a background member of the tree
        /// (keyed by pid, so a stale entry also refuses); a tree recording of the same vessel
        /// (same pid, launch guids not conclusively different); the same launch identity as
        /// a tree recording or the recorded vessel (equal launch guid, or linked through an
        /// identity link row such as the one an undock writes); a part that was on the
        /// recorded vessel during this recorder's life (<see cref="OwnSplitEvidence"/>, a
        /// decoupled stage and an undocked piece keep their part persistentIds); a vessel the
        /// decouple callback saw come off the recorded vessel or a background member; and,
        /// while a split check is pending, every vessel but the current foreign anchor.
        /// </summary>
        internal static string ClassifyLiveVessel(
            uint vesselPid,
            string vesselGuid,
            uint focusVesselPid,
            ICollection<uint> backgroundMapPids,
            Dictionary<string, Recording> treeRecordings,
            IReadOnlyList<uint> vesselPartPids = null,
            OwnSplitEvidence evidence = null)
        {
            if (vesselPid == 0u)
                return ReasonNoPid;
            if (focusVesselPid != 0u && vesselPid == focusVesselPid)
                return ReasonFocus;
            if (backgroundMapPids != null && backgroundMapPids.Contains(vesselPid))
                return ReasonBackgroundMember;
            bool haveGuid = !string.IsNullOrEmpty(vesselGuid);
            if (treeRecordings != null)
            {
                foreach (Recording rec in treeRecordings.Values)
                {
                    if (rec == null)
                        continue;
                    if (rec.VesselPersistentId == vesselPid
                        && !VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, vesselGuid))
                        return ReasonTreeRecording;
                    if (haveGuid
                        && string.Equals(rec.RecordedVesselGuid, vesselGuid, StringComparison.OrdinalIgnoreCase))
                        return ReasonSameLaunch;
                }
            }
            if (evidence == null)
                return null;
            if (haveGuid
                && VesselLaunchIdentity.GuidsPositivelySameIdentity(evidence.RecordedVesselGuid, vesselGuid))
                return ReasonSameLaunch;
            if (vesselPartPids != null && evidence.RecordedVesselPartCount > 0)
            {
                for (int i = 0; i < vesselPartPids.Count; i++)
                {
                    if (evidence.WasRecordedVesselPart(vesselPartPids[i]))
                        return ReasonOwnSplitParts;
                }
            }
            if (CameOffOwnDecouple(vesselPid, evidence.RecordedVesselPid, backgroundMapPids,
                    evidence.DecoupleOriginByNewPid))
                return ReasonDecoupleCreated;
            if (evidence.SplitCheckPending
                && (evidence.CurrentForeignPid == 0u || vesselPid != evidence.CurrentForeignPid))
                return ReasonSplitPending;
            return null;
        }

        /// <summary>
        /// True when <c>onPartDeCoupleNewVesselComplete</c> recorded <paramref name="vesselPid"/>
        /// as a new vessel and its origin chain (each fragment's own origin) reaches the
        /// recorded vessel or a background member of the tree. False when the vessel has no
        /// recorded origin or its chain ends at another vessel (a fragment of someone else's
        /// station). Pure, cycle-safe, allocation-free.
        /// </summary>
        internal static bool CameOffOwnDecouple(
            uint vesselPid,
            uint recordedVesselPid,
            ICollection<uint> backgroundMapPids,
            IReadOnlyDictionary<uint, uint> decoupleOriginByNewPid)
        {
            if (vesselPid == 0u || decoupleOriginByNewPid == null || decoupleOriginByNewPid.Count == 0)
                return false;
            uint current = vesselPid;
            for (int hop = 0; hop < MaxDecoupleOriginHops; hop++)
            {
                if (!decoupleOriginByNewPid.TryGetValue(current, out uint origin) || origin == 0u)
                    return false;
                if (recordedVesselPid != 0u && origin == recordedVesselPid)
                    return true;
                if (backgroundMapPids != null && backgroundMapPids.Contains(origin))
                    return true;
                if (origin == vesselPid)
                    return false;
                current = origin;
            }
            return false;
        }

        /// <summary>
        /// Picks the foreign anchor among <paramref name="candidates"/> (all
        /// <see cref="AnchorCandidateSource.ForeignLive"/>) whose distance from
        /// <paramref name="focusWorldPosition"/> is less than
        /// <paramref name="maxDistanceExclusive"/>: the stock target when it is one of them,
        /// else the current foreign anchor while it stays in range (no flapping between two
        /// stations), else the nearest (ties by lower pid). Returns found=false when
        /// <paramref name="inTreeFound"/> (in-tree anchors always win) or none is in range.
        /// </summary>
        internal static (RecordingAnchorCandidate candidate, double distance, bool found, string rule) Pick(
            bool inTreeFound,
            IReadOnlyList<RecordingAnchorCandidate> candidates,
            Vector3d focusWorldPosition,
            uint stockTargetPid,
            uint currentForeignPid,
            double maxDistanceExclusive)
        {
            if (inTreeFound || candidates == null || candidates.Count == 0)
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
                double distance = Vector3d.Distance(focusWorldPosition, candidate.WorldPos);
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

    /// <summary>
    /// What the active recorder knows about its own splits, for
    /// <see cref="ForeignAnchorSelection.ClassifyLiveVessel"/>: the persistentId of every part
    /// seen on the recorded vessel during this recorder's life (a stage that decouples or a
    /// piece that undocks keeps its part persistentIds, so the lineage refuses it in the very
    /// frame it appears, before or after the split bookkeeping runs), the recorded vessel's pid
    /// and launch guid, whether a split check is pending, the current foreign anchor's pid and
    /// the decouple callback's new-vessel origins. One instance per recorder, refilled per scan;
    /// the part set only grows.
    /// </summary>
    internal sealed class OwnSplitEvidence
    {
        private readonly HashSet<uint> recordedVesselPartPids = new HashSet<uint>();
        private uint observedVesselPid;
        private int observedPartCount = -1;

        internal uint RecordedVesselPid;
        internal string RecordedVesselGuid;
        internal bool SplitCheckPending;
        internal uint CurrentForeignPid;
        internal IReadOnlyDictionary<uint, uint> DecoupleOriginByNewPid;

        internal int RecordedVesselPartCount => recordedVesselPartPids.Count;

        internal bool WasRecordedVesselPart(uint partPid)
            => partPid != 0u && recordedVesselPartPids.Contains(partPid);

        /// <summary>
        /// True when the recorded vessel's parts must be read again: a different vessel, or a
        /// part count other than the last one read (a dock adds parts, a split removes them).
        /// </summary>
        internal bool NeedsPartRefresh(uint vesselPid, int partCount)
            => vesselPid != observedVesselPid || partCount != observedPartCount;

        /// <summary>Adds the recorded vessel's current parts to the lineage (never removes).
        /// Returns how many were new.</summary>
        internal int ObserveRecordedVesselParts(uint vesselPid, IReadOnlyList<uint> partPids)
        {
            int added = 0;
            if (partPids != null)
            {
                for (int i = 0; i < partPids.Count; i++)
                {
                    if (partPids[i] != 0u && recordedVesselPartPids.Add(partPids[i]))
                        added++;
                }
            }
            observedVesselPid = vesselPid;
            observedPartCount = partPids?.Count ?? 0;
            return added;
        }
    }
}
