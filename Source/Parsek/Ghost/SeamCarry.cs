using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One recording whose vessel goes on in other recordings soon after its end.</summary>
    internal struct SeamCarryLink
    {
        /// <summary>The ending recording's row.</summary>
        public int From;
        /// <summary>The rows its vessel goes on in: the next piece of its chain, or every ship that leaves its dock,
        /// undock, EVA or boarding. Null for a chain pause too long to carry the ghost over (it stands).</summary>
        public int[] Successors;
        /// <summary>When the last of them has its first sample.</summary>
        public double UntilUT;
        /// <summary>The successors take some frames to build. False for a chain piece, which is built in the frame
        /// it starts.</summary>
        public bool WaitsForBuild;
    }

    /// <summary>
    /// The seam between two recordings (todo SHIPS-BLINK-AT-DOCK-SEAM). A recording's last sample is the physics
    /// tick before the split and the next ones' first sample the tick after it, up to a quarter of a second later at a
    /// boarding, so in between no recording covers the clock, and the new ghosts then need a few frames to be
    /// built. The ending ghost is drawn on across that, moving as it last moved, until the ghosts that take
    /// over are drawn. Pure decisions; <c>GhostPlaybackEngine.SeamCarry.cs</c> applies them.
    /// </summary>
    internal static class SeamCarry
    {
        /// <summary>The longest pause between two recordings that counts as one split. A longer one is a
        /// stretch nobody recorded (<c>ParsekPlaybackPolicy</c>'s continuation coast).</summary>
        internal const double MaxGapSeconds = 0.5;

        /// <summary>The longest pause of a chain the ended ghost stands through when it has no orbit to coast on.</summary>
        internal const double MaxStandingPauseSeconds = 5.0;

        /// <summary>How long past the successors' start the old ghost waits for their ghosts.</summary>
        internal const double MaxBuildWaitSeconds = 0.5;

        /// <summary>The stretch before the last sample the motion is read from.</summary>
        internal const double MotionBaselineSeconds = 0.1;

        private const double Epsilon = 1e-6;

        /// <summary>
        /// The UT of the last authored sample, from which the ghost is carried on: a point or the end of an
        /// orbit segment. A recording's end may lie a moment after it. The end itself when nothing authored lies
        /// within <see cref="MaxGapSeconds"/> before it.
        /// </summary>
        internal static double BaseUT(IPlaybackTrajectory traj)
        {
            double authored = double.NaN;
            if (traj.Points != null && traj.Points.Count > 0)
                authored = traj.Points[traj.Points.Count - 1].ut;
            if (traj.OrbitSegments != null && traj.OrbitSegments.Count > 0)
            {
                double end = traj.OrbitSegments[traj.OrbitSegments.Count - 1].endUT;
                if (double.IsNaN(authored) || end > authored)
                    authored = end;
            }
            return !double.IsNaN(authored) && authored < traj.EndUT && traj.EndUT - authored <= MaxGapSeconds
                ? authored : traj.EndUT;
        }

        /// <summary>
        /// Is the ending ghost drawn at <paramref name="ut"/> by its motion? From its last sample until the
        /// successors' first one, then until they are drawn, <see cref="MaxBuildWaitSeconds"/> at most.
        /// </summary>
        internal static bool IsCarried(
            double ut, double baseUT, double untilUT, bool waitsForBuild, bool successorsDrawn)
        {
            if (!(ut > baseUT + Epsilon) || double.IsNaN(untilUT))
                return false;
            if (ut < untilUT - Epsilon)
                return true;
            return waitsForBuild && !successorsDrawn && ut <= untilUT + MaxBuildWaitSeconds;
        }

        /// <summary>
        /// How long the ended ghost of a chain stands waiting for the next piece's: the pause itself when it is known
        /// (<paramref name="untilUT"/>, 0 for none), and a moment more for the build.
        /// </summary>
        internal static double StandingSeconds(double endUT, double untilUT) =>
            Math.Max(ChainHandoffLogic.DefaultBridgeMaxSeconds,
                untilUT > endUT ? untilUT - endUT + ChainHandoffLogic.DefaultBridgeMaxSeconds : 0.0);

        /// <summary>The way the ghost has gone <paramref name="carrySeconds"/> after <paramref name="atBase"/>, at the
        /// speed it had over the <paramref name="baselineSeconds"/> before.</summary>
        internal static Vector3d Offset(
            Vector3d beforeBase, Vector3d atBase, double baselineSeconds, double carrySeconds)
        {
            if (!(baselineSeconds > 0) || !(carrySeconds > 0))
                return Vector3d.zero;
            Vector3d offset = (atBase - beforeBase) * (carrySeconds / baselineSeconds);
            return double.IsNaN(offset.sqrMagnitude) || double.IsInfinity(offset.sqrMagnitude)
                ? Vector3d.zero : offset;
        }

        /// <summary>
        /// Every recording that ends at a seam: its chain's next piece, or the recordings its ending branch point
        /// opens, start within <see cref="MaxGapSeconds"/> of its end. Debris is no successor (a stage is not the
        /// ship going on), and a ship that was destroyed is not carried on.
        /// </summary>
        internal static List<SeamCarryLink> BuildLinks(IReadOnlyList<Recording> recordings)
        {
            var links = new List<SeamCarryLink>();
            var openedBy = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var chains = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null)
                    continue;
                if (!string.IsNullOrEmpty(rec.ChainId))
                    Add(chains, ChainKey(rec), i);
                if (rec.IsDebris || string.IsNullOrEmpty(rec.ParentBranchPointId))
                    continue;
                Add(openedBy, BranchKey(rec, rec.ParentBranchPointId), i);
            }
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || rec.TerminalStateValue == TerminalState.Destroyed)
                    continue;
                int next = NextPiece(recordings, chains, rec);
                if (next >= 0)
                {
                    double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recordings[next]);
                    double pause = startUT - rec.EndUT;
                    if (pause > Epsilon && pause <= MaxStandingPauseSeconds)
                        links.Add(new SeamCarryLink
                        {
                            From = i, Successors = pause <= MaxGapSeconds ? new[] { next } : null, UntilUT = startUT,
                        });
                    continue;
                }
                if (string.IsNullOrEmpty(rec.ChildBranchPointId)
                    || !openedBy.TryGetValue(BranchKey(rec, rec.ChildBranchPointId), out List<int> children))
                    continue;
                double untilUT = double.NaN;
                List<int> near = null;
                foreach (int child in children)
                {
                    double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recordings[child]);
                    if (child == i || !(Math.Abs(startUT - rec.EndUT) <= MaxGapSeconds))
                        continue;
                    (near ?? (near = new List<int>())).Add(child);
                    untilUT = double.IsNaN(untilUT) ? startUT : Math.Max(untilUT, startUT);
                }
                if (near != null)
                    links.Add(new SeamCarryLink
                    {
                        From = i, Successors = near.ToArray(), UntilUT = untilUT, WaitsForBuild = true,
                    });
            }
            return links;
        }

        // RecordingChainQueries.NextChainIndexAfter over the recording's own chain alone.
        private static int NextPiece(
            IReadOnlyList<Recording> recordings, Dictionary<string, List<int>> chains, Recording rec)
        {
            int next = -1;
            if (string.IsNullOrEmpty(rec.ChainId) || !chains.TryGetValue(ChainKey(rec), out List<int> pieces))
                return next;
            foreach (int piece in pieces)
                if (recordings[piece].ChainIndex > rec.ChainIndex
                    && (next < 0 || recordings[piece].ChainIndex < recordings[next].ChainIndex))
                    next = piece;
            return next;
        }

        private static void Add(Dictionary<string, List<int>> rows, string key, int row)
        {
            if (!rows.TryGetValue(key, out List<int> of))
                rows[key] = of = new List<int>();
            of.Add(row);
        }

        private static string ChainKey(Recording rec) =>
            (rec.TreeId ?? "") + "|" + rec.ChainId + "|"
            + rec.ChainBranch.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string BranchKey(Recording rec, string branchPointId) =>
            (rec.TreeId ?? "") + "|" + branchPointId;
    }

    /// <summary>The seams of the committed list, found again when it changes.</summary>
    internal sealed class SeamCarryTable
    {
        private IReadOnlyList<Recording> source;
        private int version = int.MinValue;
        private int count = -1;
        private List<SeamCarryLink> links = new List<SeamCarryLink>();

        /// <summary>Writes each seam into the flags of the recording that ends at it.</summary>
        internal void Stamp(TrajectoryPlaybackFlags[] flags, IReadOnlyList<Recording> recordings, int stateVersion)
        {
            if (!ReferenceEquals(source, recordings) || version != stateVersion || count != recordings.Count)
            {
                source = recordings;
                version = stateVersion;
                count = recordings.Count;
                links = SeamCarry.BuildLinks(recordings);
                ParsekLog.Verbose("SeamCarry", "Seams between recordings: links="
                    + links.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " recordings="
                    + count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            for (int k = 0; k < links.Count; k++)
            {
                SeamCarryLink link = links[k];
                if (link.From >= flags.Length)
                    continue;
                flags[link.From].seamSuccessors = link.Successors;
                flags[link.From].seamUntilUT = link.UntilUT;
                flags[link.From].seamWaitsForBuild = link.WaitsForBuild;
            }
        }
    }

    /// <summary>The placement half: moves a ghost placed this frame on by a world offset, and keeps the offset
    /// through the later re-placements of the same frame.</summary>
    internal interface ISeamCarryPositioner
    {
        void CarryOn(GhostPlaybackState state, Vector3d worldOffset);
    }
}
