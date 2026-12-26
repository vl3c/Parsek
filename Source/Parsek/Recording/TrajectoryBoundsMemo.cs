using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The UT facts of one recording that several passes ask for every frame and that take a walk
    /// of all its track sections to work out: its sampled bounds
    /// (<c>Recording.TryGetActualTrajectoryBounds</c>, behind StartUT and EndUT), the
    /// bounds of what a ghost can play
    /// (<see cref="PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds"/>) and where
    /// its predicted section starts (todo FRAME-COST-MANY-RECORDINGS).
    ///
    /// <para><b>Never stale, whoever changes the recording.</b> The facts read three lists of
    /// structs and, per section, the one list its frame plays from. The memo holds each of those
    /// list objects with the change counter it had (<see cref="ListVersion"/>), and
    /// <see cref="IsCurrent"/> compares them on every read. ExplicitStartUT and ExplicitEndUT are
    /// not in it: the callers apply them to the answer.</para>
    /// </summary>
    internal sealed class TrajectoryBoundsMemo
    {
        internal bool HasActual;
        internal double ActualStartUT;
        internal double ActualEndUT;
        internal bool HasPlayable;
        internal double PlayableStartUT;
        internal double PlayableEndUT;
        internal bool HasPredictedSection;
        internal double PredictedSectionStartUT;

        private static readonly List<TrajectoryPoint>[] NoPointLists = new List<TrajectoryPoint>[0];
        private static readonly List<OrbitSegment>[] NoSegmentLists = new List<OrbitSegment>[0];
        private static readonly int[] NoVersions = new int[0];

        private List<TrajectoryPoint> points;
        private int pointsVersion;
        private List<OrbitSegment> segments;
        private int segmentsVersion;
        private List<TrackSection> sections;
        private int sectionsVersion;
        private List<TrajectoryPoint>[] sectionFrames = NoPointLists;
        private int[] sectionFramesVersion = NoVersions;
        private int sectionFramesCount;
        private List<OrbitSegment>[] sectionCheckpoints = NoSegmentLists;
        private int[] sectionCheckpointsVersion = NoVersions;
        private int sectionCheckpointsCount;

        private static readonly AccessTools.FieldRef<List<TrajectoryPoint>, int> PointsVersion =
            ListVersion.Bind<TrajectoryPoint>();
        private static readonly AccessTools.FieldRef<List<OrbitSegment>, int> SegmentsVersion =
            ListVersion.Bind<OrbitSegment>();
        private static readonly AccessTools.FieldRef<List<TrackSection>, int> SectionsVersion =
            ListVersion.Bind<TrackSection>();

        /// <summary>False when this runtime's lists carry no usable change counter.</summary>
        internal static readonly bool Usable =
            PointsVersion != null && SegmentsVersion != null && SectionsVersion != null;

        /// <summary>Whether these lists are the ones the facts were read from, unchanged since.</summary>
        internal bool IsCurrent(
            List<TrajectoryPoint> pointsNow, List<OrbitSegment> segmentsNow, List<TrackSection> sectionsNow)
        {
            if (!ReferenceEquals(points, pointsNow)
                || !ReferenceEquals(segments, segmentsNow)
                || !ReferenceEquals(sections, sectionsNow))
                return false;
            if (points != null && PointsVersion(points) != pointsVersion)
                return false;
            if (segments != null && SegmentsVersion(segments) != segmentsVersion)
                return false;
            if (sections != null && SectionsVersion(sections) != sectionsVersion)
                return false;
            for (int i = 0; i < sectionFramesCount; i++)
                if (PointsVersion(sectionFrames[i]) != sectionFramesVersion[i])
                    return false;
            for (int i = 0; i < sectionCheckpointsCount; i++)
                if (SegmentsVersion(sectionCheckpoints[i]) != sectionCheckpointsVersion[i])
                    return false;
            return true;
        }

        /// <summary>
        /// Holds these lists as they are now, in place of what it held. The caller writes the facts
        /// it read from them into it.
        /// </summary>
        internal void Hold(
            List<TrajectoryPoint> pointsNow, List<OrbitSegment> segmentsNow, List<TrackSection> sectionsNow)
        {
            points = pointsNow;
            pointsVersion = points != null ? PointsVersion(points) : 0;
            segments = segmentsNow;
            segmentsVersion = segments != null ? SegmentsVersion(segments) : 0;
            sections = sectionsNow;
            sectionsVersion = sections != null ? SectionsVersion(sections) : 0;
            HoldSectionLists();
        }

        /// <summary>
        /// Holds the list each section plays from, the one
        /// <see cref="PlaybackTrajectoryBoundsResolver.HasPlayablePayload"/> and the bounds walks
        /// read; which one that is, and every other section field, is under the sections' own counter.
        /// </summary>
        private void HoldSectionLists()
        {
            int frameLists = 0, checkpointLists = 0;
            int count = sections == null ? 0 : sections.Count;
            for (int i = 0; i < count; i++)
            {
                TrackSection section = sections[i];
                if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    if (section.checkpoints == null)
                        continue;
                    if (checkpointLists == sectionCheckpoints.Length)
                    {
                        Array.Resize(ref sectionCheckpoints, count - i + checkpointLists);
                        Array.Resize(ref sectionCheckpointsVersion, sectionCheckpoints.Length);
                    }
                    sectionCheckpoints[checkpointLists] = section.checkpoints;
                    sectionCheckpointsVersion[checkpointLists++] = SegmentsVersion(section.checkpoints);
                }
                else if (section.frames != null)
                {
                    if (frameLists == sectionFrames.Length)
                    {
                        Array.Resize(ref sectionFrames, count - i + frameLists);
                        Array.Resize(ref sectionFramesVersion, sectionFrames.Length);
                    }
                    sectionFrames[frameLists] = section.frames;
                    sectionFramesVersion[frameLists++] = PointsVersion(section.frames);
                }
            }
            Array.Clear(sectionFrames, frameLists, sectionFrames.Length - frameLists);
            Array.Clear(sectionCheckpoints, checkpointLists, sectionCheckpoints.Length - checkpointLists);
            sectionFramesCount = frameLists;
            sectionCheckpointsCount = checkpointLists;
        }
    }
}
