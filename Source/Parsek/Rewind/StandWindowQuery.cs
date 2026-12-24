using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A vessel a finished flight left in the world, and how long it stood there.</summary>
    internal struct StandWindow
    {
        internal Recording Flight;
        internal double FromUT;
        /// <summary>NaN while it still stands.</summary>
        internal double UntilUT;
    }

    /// <summary>
    /// Which flights left a vessel behind, from when until when (race design 7.7, addition A2): from the
    /// flight's end until the vessel is flown again, docked to or boarded, recovered, deleted or lost.
    /// Only vessels a player can fly count: no debris, kerbal, flag or part placed on the ground.
    ///
    /// <para>It answers for the whole timeline, not for the world as it is now: a vessel recovered at a
    /// later date than the clock's, before a rewind, stood until that date.</para>
    /// </summary>
    internal static class StandWindowQuery
    {
        /// <summary>
        /// The recorder's own seams (a switch, a dock, a recovery in the frame after the last sample) leave
        /// gaps far below this. A vessel that stood for less was not left behind.
        /// </summary>
        internal const double ShortestStandSeconds = 1.0;

        private static IReadOnlyList<Recording> cachedErs;
        private static IReadOnlyList<GameAction> cachedEls;
        private static int cachedLinkRows;
        private static IReadOnlyList<StandWindow> cached;

        /// <summary>
        /// Of the own model. The effective sets are the same lists until something changes, so an unchanged
        /// model costs nothing.
        /// </summary>
        internal static IReadOnlyList<StandWindow> Live()
        {
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            IReadOnlyList<GameAction> els = EffectiveState.ComputeELS();
            if (cached == null || !ReferenceEquals(ers, cachedErs) || !ReferenceEquals(els, cachedEls)
                || cachedLinkRows != VesselLaunchIdentity.LinkRowsVersion)
            {
                cached = Compute(ers, RecordingStore.CommittedTrees, els);
                cachedErs = ers;
                cachedEls = els;
                cachedLinkRows = VesselLaunchIdentity.LinkRowsVersion;
            }
            return cached;
        }

        internal static void ResetForTesting()
        {
            cached = null;
            cachedErs = null;
            cachedEls = null;
        }

        /// <summary>In the order of <paramref name="ers"/>.</summary>
        internal static List<StandWindow> Compute(IReadOnlyList<Recording> ers, IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<GameAction> els)
        {
            var flights = new FlightIndex(ers, trees);
            Func<string, bool> gone = id => !flights.ById.ContainsKey(id);
            // Those of the rewind holds, over all time: what ends a hold there ends a stand here.
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaimsInWindow(
                trees, double.NegativeInfinity, double.PositiveInfinity, gone, out _);
            List<ReFlyInvokeHold.ChangeClaim> losses = ReFlyInvokeHold.CollectLossClaims(
                els, double.NegativeInfinity, gone, out _, id => flights.ById[id]);
            Dictionary<string, List<double>> removals = Removals(els);

            var windows = new List<StandWindow>();
            foreach (Recording rec in ers)
            {
                if (!LeavesAVessel(rec, flights))
                    continue;
                double end = rec.EndUT;
                // A touchdown under parachutes that was only predicted is later than the real flight: a stage
                // that was deleted on its way down never stood.
                double flownUntil = KerbalsModule.RecoveryHoldEndUT(rec);
                var ends = new List<double>();
                Action<double> endAt = ut =>
                {
                    if (ut > flownUntil - ShortestStandSeconds)
                        ends.Add(Math.Max(ut, end));
                };
                foreach (ReFlyInvokeHold.ChangeClaim claim in claims)
                {
                    if (IsClaimOn(claim, rec))
                        endAt(claim.UT);
                }
                foreach (ReFlyInvokeHold.ChangeClaim loss in losses)
                {
                    if (loss.RecordingId == rec.RecordingId || loss.Names(rec.VesselPersistentId, rec.RecordedVesselGuid))
                        endAt(loss.UT);
                }
                List<double> rows;
                if (removals.TryGetValue(rec.RecordingId, out rows))
                    rows.ForEach(endAt);
                ContinuationTakeover next = GhostCommNetMath.ResolveContinuationTakeover(end, ends, flights.OthersOf(rec));
                if (next.Kind == ContinuationTakeoverKind.CarriedAtEnd
                    || next.Kind == ContinuationTakeoverKind.HoldUntil && next.TakeoverUT - end < ShortestStandSeconds)
                    continue;
                windows.Add(new StandWindow { Flight = rec, FromUT = end, UntilUT = next.TakeoverUT });
            }
            return windows;
        }

        /// <summary>
        /// The type its own snapshot has; null when none says. The ghost's stands in for a vessel snapshot
        /// that was let go in this session.
        /// </summary>
        internal static VesselType? SnapshotType(Recording rec)
        {
            VesselType type;
            string text = rec.VesselSnapshot?.GetValue("type") ?? rec.GhostVisualSnapshot?.GetValue("type");
            return !string.IsNullOrEmpty(text) && Enum.TryParse(text, true, out type) && type != VesselType.Unknown
                ? type : (VesselType?)null;
        }

        private static bool LeavesAVessel(Recording rec, FlightIndex flights)
        {
            VesselType? type = SnapshotType(rec);
            if (rec.IsDebris || rec.ChainBranch > 0 || rec.VesselDestroyed || double.IsNaN(rec.EndUT) || double.IsInfinity(rec.EndUT)
                || !string.IsNullOrEmpty(rec.EvaCrewName) || string.Equals(rec.StartSituation, "EVA", StringComparison.OrdinalIgnoreCase)
                || type.HasValue && VesselTypeKinds.IsRefused(type.Value))
                return false;
            if (!rec.TerminalStateValue.HasValue)
            {
                // A middle piece of a flight has no ending of its own. One without an ending that is the last is
                // read from its snapshot, as the end spawn reads it.
                TerminalState ending;
                if (flights.HasLaterPiece(rec) || !GhostPlaybackLogic.TryMapSituationNameToTerminalState(
                        rec.VesselSnapshot?.GetValue("sit"), out ending) || !GhostPlaybackLogic.IsSpawnableTerminal(ending))
                    return false;
            }
            else if (!GhostPlaybackLogic.HasSpawnableTerminal(rec))
                return false;
            // A flight that was flown on later is a leaf here all the same: the vessel stood in between.
            RecordingTree tree;
            return !flights.TreeOf.TryGetValue(rec.RecordingId, out tree) || IsLeaf(rec, tree);
        }

        private static bool IsLeaf(Recording rec, RecordingTree tree)
        {
            return string.IsNullOrEmpty(rec.ChildBranchPointId)
                ? !GhostPlaybackLogic.IsNonLeafInTree(rec, tree)
                : GhostPlaybackLogic.IsContinuationOwnershipLeaf(rec, tree);
        }

        /// <summary>
        /// True for a piece whose vessel its own mission flies on: a later piece of its chain, or a child that is
        /// the same vessel. Such a piece has no ending of its own and leaves nothing standing.
        /// </summary>
        internal static bool GoesOnInItsMission(Recording rec, RecordingTree tree)
        {
            if (!string.IsNullOrEmpty(rec.ChainId) && rec.ChainBranch == 0)
            {
                foreach (Recording other in tree.Recordings.Values)
                {
                    if (other.ChainId == rec.ChainId && other.ChainBranch == 0 && other.ChainIndex > rec.ChainIndex)
                        return true;
                }
            }
            return !IsLeaf(rec, tree);
        }

        /// <summary>
        /// By the launch, as everywhere. A claim that names none is taken for this vessel's by the craft's
        /// number, as the ghost chains take it.
        /// </summary>
        private static bool IsClaimOn(ReFlyInvokeHold.ChangeClaim claim, Recording rec)
        {
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(claim.LaunchGuid, rec.RecordedVesselGuid)
                || claim.Pid == rec.VesselPersistentId
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(claim.LaunchGuid, rec.RecordedVesselGuid);
        }

        /// <summary>
        /// When a recovery, a deletion or an end outside every recording was filed, by the flight that left the
        /// vessel. One from before that flight's end is about something else, as a dropped stage's refund is
        /// (<see cref="Compute"/> leaves it out).
        /// </summary>
        private static Dictionary<string, List<double>> Removals(IReadOnlyList<GameAction> els)
        {
            var byFlight = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            foreach (GameAction row in els)
            {
                if (string.IsNullOrEmpty(row.RecordingId)
                    || row.Type != GameActionType.VesselEnded
                    && !RecoveredRecordingEvidence.IsRecoveryRow(row, row.RecordingId, double.NegativeInfinity)
                    && !RecoveredRecordingEvidence.IsVesselTerminatedRow(row, row.RecordingId, double.NegativeInfinity))
                    continue;
                List<double> rows;
                if (!byFlight.TryGetValue(row.RecordingId, out rows))
                    byFlight.Add(row.RecordingId, rows = new List<double>());
                rows.Add(row.UT);
            }
            return byFlight;
        }

        /// <summary>The flights by what tells which of them fly one vessel.</summary>
        private sealed class FlightIndex
        {
            internal readonly Dictionary<string, Recording> ById = new Dictionary<string, Recording>(StringComparer.Ordinal);
            internal readonly Dictionary<string, RecordingTree> TreeOf = new Dictionary<string, RecordingTree>(StringComparer.Ordinal);
            private readonly Dictionary<uint, List<Recording>> byPid = new Dictionary<uint, List<Recording>>();
            private readonly Dictionary<string, List<Recording>> byGuid = new Dictionary<string, List<Recording>>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, List<Recording>> byChain = new Dictionary<string, List<Recording>>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> lastPiece = new Dictionary<string, int>(StringComparer.Ordinal);

            internal FlightIndex(IReadOnlyList<Recording> ers, IReadOnlyList<RecordingTree> trees)
            {
                foreach (Recording rec in ers)
                {
                    ById[rec.RecordingId] = rec;
                    Add(byPid, rec.VesselPersistentId, rec);
                    string guid = VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid);
                    if (guid != null)
                        Add(byGuid, guid, rec);
                    if (!string.IsNullOrEmpty(rec.ChainId) && rec.ChainBranch == 0)
                        Add(byChain, rec.ChainId, rec);
                }
                foreach (RecordingTree tree in trees)
                {
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        TreeOf[rec.RecordingId] = tree;
                        NotePiece(rec);
                    }
                }
                foreach (Recording rec in ers)
                    NotePiece(rec);
            }

            private void NotePiece(Recording rec)
            {
                int last;
                if (!string.IsNullOrEmpty(rec.ChainId) && rec.ChainBranch == 0
                    && (!lastPiece.TryGetValue(rec.ChainId, out last) || last < rec.ChainIndex))
                    lastPiece[rec.ChainId] = rec.ChainIndex;
            }

            private static void Add<T>(Dictionary<T, List<Recording>> index, T key, Recording rec)
            {
                List<Recording> list;
                if (!index.TryGetValue(key, out list))
                    index.Add(key, list = new List<Recording>());
                list.Add(rec);
            }

            private static List<Recording> At<T>(Dictionary<T, List<Recording>> index, T key)
            {
                List<Recording> list;
                return key != null && index.TryGetValue(key, out list) ? list : new List<Recording>();
            }

            /// <summary>
            /// Of all pieces, as the end spawn asks it, also of one that a Re-Fly replaced: the flight up to the
            /// rewind goes on in the new one.
            /// </summary>
            internal bool HasLaterPiece(Recording rec)
            {
                int last;
                return !string.IsNullOrEmpty(rec.ChainId) && lastPiece.TryGetValue(rec.ChainId, out last) && last > rec.ChainIndex;
            }

            /// <summary>When the other flights of the same vessel are shown.</summary>
            internal List<KeyValuePair<double, double>> OthersOf(Recording rec)
            {
                var others = new List<Recording>();
                others.AddRange(At(byPid, rec.VesselPersistentId).FindAll(r => VesselLaunchIdentity.RecordingsShareLaunch(rec, r)));
                others.AddRange(At(byChain, rec.ChainId).FindAll(r => r.ChainIndex > rec.ChainIndex));
                string guid = VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid);
                others.AddRange(At(byGuid, guid));
                // Parsek gives a ship it puts back a new launch; the link rows join the two.
                foreach (string joined in VesselLaunchIdentity.GuidsJoinedThroughLinks(guid) ?? new List<string>())
                    others.AddRange(At(byGuid, joined));
                others.RemoveAll(r => ReferenceEquals(r, rec));
                return others.ConvertAll(r => new KeyValuePair<double, double>(
                    PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(r), r.EndUT));
            }
        }
    }
}
