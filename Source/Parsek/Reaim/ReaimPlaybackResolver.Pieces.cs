using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // The later-piece turn's resolver entry (W1 step D, todo REAIM-LATER-PIECE-TURN). A turned piece
    // of the transfer member's vessel line resolves the TRANSFER member's window first (the same
    // entry every other reader of that window gets), takes its psi, and builds the piece's turned
    // surface once per (piece, window) in the same cache, under the same per-member and total caps.
    // A piece the unit does not substitute (its use's switch off, not listed, the set declined), a
    // window that missed or kept today's look, or a psi of 0 hands the recorded piece back.
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>
        /// The playback trajectory of one later piece this frame: a
        /// <see cref="ReaimedPieceTrajectory"/> turned by the transfer member's window psi, or
        /// <paramref name="piece"/> itself (faithful). <paramref name="transfer"/> and
        /// <paramref name="transferSegments"/> are the unit's transfer member key and segments; the
        /// clock arguments are the unit's, so the window is the one the transfer resolves.
        /// </summary>
        internal IPlaybackTrajectory ResolvePieceForFrame(
            in ReaimMemberKey transfer,
            IReadOnlyList<OrbitSegment> transferSegments,
            IPlaybackTrajectory piece,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double unitPhaseAnchorUT, double unitSpanStartUT, double unitSpanEndUT, double unitCadenceSeconds,
            double currentUT,
            out long windowIndex)
        {
            windowIndex = -1;
            if (piece == null)
                return null;
            if (!TryResolvePieceEntry(transfer, transferSegments, piece, plan, schedule,
                    unitPhaseAnchorUT, unitSpanStartUT, unitSpanEndUT, unitCadenceSeconds, currentUT,
                    out CacheEntry entry, out windowIndex))
                return piece;
            return new ReaimedPieceTrajectory(piece, entry.PieceSurface, entry.OrbitArrivalTurnDeg, plan.TargetBody);
        }

        /// <summary>
        /// The turned orbit segments of the later piece <paramref name="pieceRecordingId"/> for the
        /// window the live clock is in, for the map / Tracking Station orbit path (the piece's
        /// recording comes from the unit's set, so the entry is the one the flight builds); false
        /// (keep the recorded segments) wherever <see cref="ResolvePieceForFrame"/> hands the
        /// recorded piece back.
        /// </summary>
        internal bool TryResolvePieceWindowSegments(
            in ReaimMemberKey transfer,
            IReadOnlyList<OrbitSegment> transferSegments,
            string pieceRecordingId,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double unitPhaseAnchorUT, double unitSpanStartUT, double unitSpanEndUT, double unitCadenceSeconds,
            double currentUT,
            out List<OrbitSegment> segments, out long windowIndex)
        {
            segments = null;
            windowIndex = -1;
            LaterPieceSet set = plan.LaterPieces;
            if (set == null || !set.TryGetSubstitutedPiece(pieceRecordingId, out ulong _, out Recording piece)
                || piece == null)
                return false;
            if (!TryResolvePieceEntry(transfer, transferSegments, piece, plan, schedule,
                    unitPhaseAnchorUT, unitSpanStartUT, unitSpanEndUT, unitCadenceSeconds, currentUT,
                    out CacheEntry entry, out windowIndex))
                return false;
            segments = entry.PieceSurface.Segments;
            return segments != null;
        }

        private bool TryResolvePieceEntry(
            in ReaimMemberKey transfer,
            IReadOnlyList<OrbitSegment> transferSegments,
            IPlaybackTrajectory piece,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double unitPhaseAnchorUT, double unitSpanStartUT, double unitSpanEndUT, double unitCadenceSeconds,
            double currentUT,
            out CacheEntry entry, out long windowIndex)
        {
            entry = default(CacheEntry);
            windowIndex = -1;
            LaterPieceSet set = plan.LaterPieces;
            if (piece == null || set == null || !set.TryGetSubstitutedPiece(piece.RecordingId, out ulong pieceDigest))
                return false;
            if (!TryResolveWindowEntry(transfer, transferSegments, plan, schedule,
                    unitPhaseAnchorUT, unitSpanStartUT, unitSpanEndUT, unitCadenceSeconds, currentUT,
                    out CacheEntry transferEntry, out windowIndex)
                || transferEntry.Segments == null)
                return false;
            double psi = transferEntry.OrbitArrivalTurnDeg;
            if (psi == 0.0 || double.IsNaN(psi) || double.IsInfinity(psi))
                return false;
            return TryGetOrBuildPieceEntry(piece, set, plan, CombinePieceDigest(pieceDigest, transfer.Digest),
                windowIndex, psi, out entry);
        }

        /// <summary>The cache digest of a piece's window entry: the piece's own build-time digest
        /// mixed with the transfer member's (the piece's turn reads the transfer's window). Pure.</summary>
        internal static ulong CombinePieceDigest(ulong pieceDigest, ulong transferDigest)
            => (pieceDigest * 1099511628211UL) ^ transferDigest ^ 0x9E3779B97F4A7C15UL;

        private bool TryGetOrBuildPieceEntry(
            IPlaybackTrajectory piece, LaterPieceSet set, ReaimMissionPlan plan, ulong digest, long window,
            double psi, out CacheEntry entry)
        {
            string pieceId = piece.RecordingId;
            var key = (pieceId, digest, window);
            if (cacheByKey.TryGetValue(key, out entry) && entry.Resolved)
            {
                entry.LastUse = ++useClock;
                cacheByKey[key] = entry;
                return true;
            }
            if (failedBuilds.Contains(key))
            {
                entry = default(CacheEntry);
                return false;
            }

            if (!OrbitArrivalTurn.PieceTurnHasRotationPeriod(set.Use, set.TargetRotationPeriodSeconds))
            {
                // Fail closed: a landing piece with no known target day is played faithful, never
                // turned with a zero wait (which would move its touchdown by psi).
                failedBuilds.Add(key);
                string skip =
                    $"later piece not turned: piece={pieceId} use={OrbitArrivalTurn.PieceUseToken(set.Use)} " +
                    $"window={window.ToString(CultureInfo.InvariantCulture)} reason=rotation-period-unknown " +
                    $"period={set.TargetRotationPeriodSeconds.ToString("R", CultureInfo.InvariantCulture)}";
                if (ParsekLog.SuppressLogging)
                    HoldBackLogLines(new List<ParsekLog.CapturedLine>
                    {
                        new ParsekLog.CapturedLine("INFO", "Reaim", skip)
                    });
                else
                    ParsekLog.Info("Reaim", skip);
                entry = default(CacheEntry);
                return false;
            }
            double holdDeltaSeconds = set.Use == LaterPieceUse.Landing
                ? psi / 360.0 * set.TargetRotationPeriodSeconds
                : 0.0;
            double bodyFixedTurn;
            OrbitArrivalTurn.TurnedPieceSurface surface;
            try
            {
                bodyFixedTurn = OrbitArrivalTurn.PieceBodyFixedTurnDeg(
                    psi, holdDeltaSeconds, set.TargetRotationPeriodSeconds);
                surface = OrbitArrivalTurn.TurnPieceSurface(piece.OrbitSegments, piece.TrackSections, piece.Points,
                    plan.TargetBody, psi, bodyFixedTurn);
            }
            catch (Exception ex)
            {
                RecordBuildFailure(key, ex);
                entry = default(CacheEntry);
                return false;
            }

            var ic = CultureInfo.InvariantCulture;
            string message =
                $"later piece turned: piece={pieceId} use={OrbitArrivalTurn.PieceUseToken(set.Use)} " +
                $"window={window.ToString(ic)} psi={psi.ToString("R", ic)} " +
                $"bodyFixedTurn={bodyFixedTurn.ToString("R", ic)} " +
                $"segments={(surface.Segments != null ? surface.Segments.Count : 0).ToString(ic)} " +
                $"sections={(surface.Sections != null ? "turned" : "delegated")} " +
                $"points={(surface.Points != null ? "turned" : "delegated")}";
            if (ParsekLog.SuppressLogging)
                HoldBackLogLines(new List<ParsekLog.CapturedLine>
                {
                    new ParsekLog.CapturedLine("INFO", "Reaim", message)
                });
            else
                ParsekLog.Info("Reaim", message);

            entry = new CacheEntry
            {
                Window = window,
                Resolved = true,
                Segments = surface.Segments,
                RecordedArrivalUT = plan.RecordedArrivalUT,
                OrbitArrivalTurnDeg = psi,
                PieceSurface = surface,
                PieceBodyFixedTurnDeg = bodyFixedTurn,
                LastUse = ++useClock
            };
            cacheByKey[key] = entry;
            entryCountByMember.TryGetValue(pieceId, out int count);
            entryCountByMember[pieceId] = count + 1;
            EvictOverflow(pieceId);
            return true;
        }
    }
}
