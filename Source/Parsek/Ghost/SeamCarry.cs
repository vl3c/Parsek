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
        /// <summary>The last sample of the ending recording (<see cref="SeamCarry.HeldUT"/>).</summary>
        public double FromUT;
        /// <summary>When the first of them has its first sample: seen from afar the ship is held until then.</summary>
        public double FirstUT;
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

        /// <summary>The longest pause of a chain the ended ghost stands through when it has no orbit to coast on and
        /// did not end on the ground (there it stands through any pause).</summary>
        internal const double MaxStandingPauseSeconds = 5.0;

        /// <summary>How long past the successors' start the old ghost waits for their ghosts.</summary>
        internal const double MaxBuildWaitSeconds = 0.5;

        /// <summary>The stretch before the last sample the motion is read from.</summary>
        internal const double MotionBaselineSeconds = 0.1;

        /// <summary>A piece of a breakup whose ghost has less than this to be drawn in is gone before it can explode
        /// by itself, so its parts explode with the ship it broke from. Counted from the piece's first
        /// sample: its recording starts at the first break of the window, up to half a second before
        /// the piece came off.</summary>
        internal const double MinPieceSeconds = 0.1;

        private const double Epsilon = 1e-6;

        /// <summary>Does this piece of a ship that broke up have a ghost of its own (<see cref="MinPieceSeconds"/>)?</summary>
        internal static bool IsDrawnPiece(IPlaybackTrajectory piece)
            => piece.EndUT - PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(piece) >= MinPieceSeconds
                && ((piece.Points != null && piece.Points.Count > 0) || piece.HasOrbitSegments || piece.SurfacePos.HasValue);

        /// <summary>Does the ship that broke up go on in this piece? Debris is not the ship, and neither is a
        /// kerbal who got out before it was lost.</summary>
        internal static bool IsShipPiece(Recording piece)
            => !piece.IsDebris && string.IsNullOrEmpty(piece.EvaCrewName) && IsDrawnPiece(piece);

        /// <summary>
        /// The UT of the last authored sample, from which the ghost is carried on: a point or the end of an
        /// orbit segment. A recording's end may lie a moment after it. The end itself when nothing authored lies
        /// within <see cref="MaxGapSeconds"/> before it.
        /// </summary>
        internal static double BaseUT(IPlaybackTrajectory traj) => LastSampleUT(traj, MaxGapSeconds);

        /// <summary>
        /// The UT of the last authored sample, at which a scene that sees the ship from afar holds it. A recording kept from
        /// the background can end a few seconds after it.
        /// </summary>
        internal static double HeldUT(IPlaybackTrajectory traj) => LastSampleUT(traj, MaxStandingPauseSeconds);

        private static double LastSampleUT(IPlaybackTrajectory traj, double withinSeconds)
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
            return !double.IsNaN(authored) && authored < traj.EndUT && traj.EndUT - authored <= withinSeconds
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
        /// When the next piece of the chain starts, until which the ended ghost stands (<paramref name="untilUT"/>,
        /// 0 for none). NaN when no pause is known.
        /// </summary>
        internal static double NextStartUT(double endUT, double untilUT) => untilUT > endUT ? untilUT : double.NaN;

        /// <summary>
        /// Is the kerbal the ending ghost of <paramref name="row"/> still shows in his seat drawn by his own ghost now?
        /// <paramref name="evaRecordingId"/> is his recording, null for a ghost that holds none. The other
        /// successors may need more frames: his takes over the drawn kerbal alone, not the ship he left.
        /// </summary>
        internal static bool IsSeatedKerbalTakenOver(
            TrajectoryPlaybackFlags[] flags, int row, string evaRecordingId, Func<int, bool> isDrawn)
        {
            if (string.IsNullOrEmpty(evaRecordingId) || flags == null || row < 0 || row >= flags.Length
                || flags[row].seamSuccessors == null)
                return false;
            foreach (int successor in flags[row].seamSuccessors)
                if (successor < flags.Length && !flags[successor].skipGhost
                    && ShipRowId.Recorded(flags[successor].recordingId) == evaRecordingId)
                    return isDrawn(successor);
            return false;
        }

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
        /// Every recording that ends at a seam: its chain's next piece, the recordings its ending branch point
        /// opens, or the later mission of its flight, start within <see cref="MaxGapSeconds"/> of its end. Debris is no successor (a stage is not the
        /// ship going on). A ship that was destroyed goes on only in the ships it broke into
        /// (<see cref="IsShipPiece"/>), never in a chain piece
        /// (one whose predicted crash a later flight flew past does, <see cref="LinkedOldTip"/>).
        /// <paramref name="seamless"/> gets the rows whose next chain piece starts at their very end, as where the
        /// optimizer cut one flight, each with that piece: there is nothing to carry there, but the ship goes on.
        /// </summary>
        /// <param name="laterMissionSeam">The seam into the later mission of a flight saved as several
        /// (<see cref="JoinedFlight.SeamAfter(Recording)"/>), or null where only the saved links count: a loop's
        /// windows do not move by it.</param>
        internal static List<SeamCarryLink> BuildLinks(
            IReadOnlyList<Recording> recordings, Dictionary<int, int> seamless = null, Func<Recording, BranchPoint> laterMissionSeam = null)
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
                if (rec == null)
                    continue;
                bool brokeUp = rec.TerminalStateValue == TerminalState.Destroyed && !LinkedOldTip.Is(rec, recordings);
                int next = brokeUp ? -1 : NextPiece(recordings, chains, rec);
                if (next >= 0)
                {
                    double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recordings[next]);
                    double pause = startUT - rec.EndUT;
                    if (pause <= Epsilon && pause >= -MaxGapSeconds)
                        seamless?.Add(i, next);
                    if ((pause > Epsilon && (pause <= MaxStandingPauseSeconds || EndsOnTheGround(rec)))
                        || (Math.Abs(pause) <= Epsilon && StandsStillBeforeItsEnd(rec)))
                        links.Add(new SeamCarryLink
                        {
                            From = i, Successors = pause <= MaxGapSeconds ? new[] { next } : null,
                            FromUT = HeldUT(rec), FirstUT = PlacedUT(recordings[next], startUT), UntilUT = startUT,
                        });
                    continue;
                }
                List<int> children;
                if (string.IsNullOrEmpty(rec.ChildBranchPointId))
                    children = PieceInTheLaterMission(recordings, rec, laterMissionSeam);
                else
                    openedBy.TryGetValue(BranchKey(rec, rec.ChildBranchPointId), out children);
                if (children == null)
                    continue;
                double untilUT = double.NaN, firstUT = double.PositiveInfinity;
                List<int> near = null;
                foreach (int child in children)
                {
                    double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recordings[child]);
                    if (child == i || !(Math.Abs(startUT - rec.EndUT) <= MaxGapSeconds)
                        || (brokeUp && !IsShipPiece(recordings[child])))
                        continue;
                    (near ?? (near = new List<int>())).Add(child);
                    firstUT = Math.Min(firstUT, PlacedUT(recordings[child], startUT));
                    untilUT = double.IsNaN(untilUT) ? startUT : Math.Max(untilUT, startUT);
                }
                if (near != null)
                    links.Add(new SeamCarryLink
                    {
                        From = i, Successors = near.ToArray(), FromUT = HeldUT(rec), FirstUT = firstUT, UntilUT = untilUT,
                        WaitsForBuild = true,
                    });
            }
            return links;
        }

        // A flight saved as several missions goes on in another tree, with no branch point between (JoinedFlight).
        private static List<int> PieceInTheLaterMission(
            IReadOnlyList<Recording> recordings, Recording rec, Func<Recording, BranchPoint> laterMissionSeam)
        {
            string child = laterMissionSeam?.Invoke(rec.ShipRowOf ?? rec)?.ChildRecordingIds[0];
            if (child == null)
                return null;
            int ship = ShipRowId.ShipOf(rec.RecordingId);
            for (int i = 0; i < recordings.Count; i++)
                if (recordings[i] != null && ShipRowId.ShipOf(recordings[i].RecordingId) == ship
                    && string.Equals(ShipRowId.Recorded(recordings[i].RecordingId), child, StringComparison.Ordinal))
                    return new List<int> { i };
            return null;
        }

        // In the air a ghost is held at its last sample to the end of its recording, and a recording cut where the
        // ship left the air can end a sample interval after it (RecordingOptimizer.MeetAtCut, for the ones cut
        // before that). In space the recording is drawn on to its end.
        private static bool StandsStillBeforeItsEnd(Recording rec) =>
            BaseUT(rec) < rec.EndUT - Epsilon && rec.TrackSections != null && rec.TrackSections.Count > 0
            && rec.TrackSections[rec.TrackSections.Count - 1].environment == SegmentEnvironment.Atmospheric;

        // A ship that ended on the ground is still there when the next piece starts, however long nobody recorded it. One
        // that ended in the air is not where it ended. A section keeps its name for a moment after a touchdown.
        internal static bool EndsOnTheGround(IPlaybackTrajectory rec) =>
            rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed
            || (rec.TrackSections != null && rec.TrackSections.Count > 0
                && EnvironmentDetector.IsSurfaceEnvironment(rec.TrackSections[rec.TrackSections.Count - 1].environment));

        // A recording's first section can stand empty for some frames: the map has no place for the ship before the first sample.
        private static double PlacedUT(Recording rec, double startUT)
        {
            if (rec.Points == null || rec.Points.Count == 0)
                return startUT;
            double firstUT = rec.Points[0].ut;
            if (!(firstUT > startUT && firstUT - startUT <= MaxGapSeconds))
                return startUT;
            if (rec.OrbitSegments != null)
                foreach (OrbitSegment segment in rec.OrbitSegments)
                    if (segment.startUT < firstUT && segment.endUT > startUT)
                        return startUT;
            return firstUT;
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

        // The rows of a further ship keep the branch points of the recordings (Recording.CreateShipRow): each ship apart.
        private static string BranchKey(Recording rec, string branchPointId) =>
            (rec.TreeId ?? "") + "|" + branchPointId + "|"
            + ShipRowId.ShipOf(rec.RecordingId).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The seams of the rows ghosts are drawn by (<see cref="PlaybackRows.WithoutTails"/>), found again when
    /// they change.</summary>
    internal sealed class SeamCarryTable
    {
        private IReadOnlyList<Recording> source;
        private int version = int.MinValue;
        private int count = -1;
        private object ships;
        private List<SeamCarryLink> links = new List<SeamCarryLink>();
        private readonly Dictionary<int, int> seamless = new Dictionary<int, int>();

        private static readonly SeamCarryTable OfRows = new SeamCarryTable();

        /// <summary>
        /// Is the ghost of <paramref name="row"/>, whose recording ends at <paramref name="endUT"/>, between its last sample
        /// (<paramref name="heldUT"/>) and the next recording of its ship? For a ghost on the clock of the game in the scenes
        /// seen from afar, which stands there; a member of a loop has its unit's own answer
        /// (<see cref="GhostPlaybackLogic.HoldAtSeam"/>).
        /// </summary>
        internal static bool TryHold(int row, double endUT, double ut, out double heldUT)
        {
            heldUT = double.NaN;
            if (!(Math.Abs(ut - endUT) <= SeamCarry.MaxStandingPauseSeconds))
                return false;
            OfRows.FindRows();
            for (int k = 0; k < OfRows.links.Count; k++)
            {
                SeamCarryLink link = OfRows.links[k];
                if (link.From != row)
                    continue;
                if (link.Successors == null || !(ut > link.FromUT) || !(ut < link.FirstUT))
                    return false;
                // The map takes a ghost off the clock of the game for a loop's, which it draws beside its real ship.
                if (GhostMapPresence.IsMaterializedForMapPresence(OfRows.source[row]))
                    return false;
                heldUT = link.FromUT;
                return true;
            }
            return false;
        }

        /// <summary>Does another recording take over the ship of <paramref name="row"/> where its recording ends?</summary>
        internal static bool GoesOn(int row)
        {
            OfRows.FindRows();
            if (OfRows.seamless.ContainsKey(row))
                return true;
            for (int k = 0; k < OfRows.links.Count; k++)
                if (OfRows.links[k].From == row)
                    return OfRows.links[k].Successors != null;
            return false;
        }

        /// <summary><see cref="Stamp"/> for the flags of every row of the scene.</summary>
        internal static void StampRows(TrajectoryPlaybackFlags[] rowFlags)
        {
            OfRows.FindRows();
            OfRows.Stamp(rowFlags);
        }

        private void FindRows() => Find(PlaybackRows.WithoutTails, RecordingStore.StateVersion, PlaybackRows.ShipRowsKey);

        private void Find(IReadOnlyList<Recording> recordings, int stateVersion, object shipRows)
        {
            if (ReferenceEquals(source, recordings) && version == stateVersion && count == recordings.Count
                && ReferenceEquals(ships, shipRows))
                return;
            source = recordings;
            version = stateVersion;
            count = recordings.Count;
            ships = shipRows;
            seamless.Clear();
            links = SeamCarry.BuildLinks(recordings, seamless, JoinedFlight.SeamAfter);
            ParsekLog.Verbose("SeamCarry", "Seams between recordings: links="
                + links.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " recordings="
                + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " seamless="
                + seamless.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Writes each seam into the flags of the row that ends at it.</summary>
        internal void Stamp(TrajectoryPlaybackFlags[] flags, IReadOnlyList<Recording> recordings, int stateVersion)
        {
            Find(recordings, stateVersion, null);
            Stamp(flags);
        }

        private void Stamp(TrajectoryPlaybackFlags[] flags)
        {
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

        /// <summary>What this frame's placement moved the ghost's root by to turn the ship about its centre of mass.</summary>
        Vector3d MassShiftOf(GhostPlaybackState state);
    }
}
