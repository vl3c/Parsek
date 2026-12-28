using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // The piece turns' resolver entry: a later piece of a turned arrival (W1 step D, todo
    // REAIM-LATER-PIECE-TURN) or a launch piece of a turned departure
    // (OrbitDepartureTurn.Pieces.cs). It resolves the TRANSFER member's window first (the same
    // entry every other reader of that window gets), takes its psi (its psiD for a launch piece), and builds the piece's turned
    // surface once per (piece, window) in the same cache, under the same per-member and total caps.
    // A piece the unit does not substitute (its use's switch off, not listed, the set declined), a
    // window that missed or kept today's look, or a psi of 0 hands the recorded piece back.
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>
        /// The playback trajectory of one later piece this frame: a
        /// <see cref="ReaimedPieceTrajectory"/> turned by the transfer member's window psi, or
        /// <paramref name="piece"/> itself (faithful). <paramref name="transfer"/> and
        /// <paramref name="transferSegments"/> are the unit's transfer member key and segments;
        /// <paramref name="window"/> is the drawn copy's, the one the transfer resolves.
        /// </summary>
        internal IPlaybackTrajectory ResolvePieceForFrame(
            in ReaimMemberKey transfer,
            IReadOnlyList<OrbitSegment> transferSegments,
            IPlaybackTrajectory piece,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule,
            long window,
            out long windowIndex)
        {
            windowIndex = -1;
            if (piece == null)
                return null;
            if (!TryResolvePieceEntry(transfer, transferSegments, piece, plan, schedule,
                    window, out CacheEntry entry, out windowIndex))
                return piece;
            return new ReaimedPieceTrajectory(
                AimedAtItsMoon(plan, windowIndex, piece, entry.OrbitArrivalTurnDeg), entry.PieceSurface, entry.PieceTurnDeg, entry.PieceTurnBodies);
        }

        /// <summary>
        /// The turned orbit segments of the later piece <paramref name="pieceRecordingId"/> for the
        /// drawn copy's <paramref name="window"/>, for the map / Tracking Station orbit path (the piece's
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
            long window,
            out List<OrbitSegment> segments, out long windowIndex)
        {
            segments = null;
            windowIndex = -1;
            if (!plan.TryGetSubstitutedPiece(pieceRecordingId, out LaterPieceSet _, out ulong _, out Recording piece)
                || piece == null)
                return false;
            piece = PlaybackRows.Drawn(piece);
            if (!TryResolvePieceEntry(transfer, transferSegments, piece, plan, schedule,
                    window, out CacheEntry entry, out windowIndex))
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
            long window,
            out CacheEntry entry, out long windowIndex)
        {
            entry = default(CacheEntry);
            windowIndex = -1;
            if (piece == null || !plan.TryGetSubstitutedPiece(
                    piece.RecordingId, out LaterPieceSet set, out ulong pieceDigest, out Recording _))
                return false;
            pieceDigest = TailDigest(pieceDigest, piece);
            if (ReferenceEquals(set, plan.ClimbPieces))
            {
                MoonLaunchTiming launches = schedule.MoonLaunch;
                double ground = window >= 0 ? launches.ClimbTurnDegrees(window) : 0.0;
                windowIndex = window;
                if (ground == 0.0)
                    return false;
                CacheEntry goesOn = default(CacheEntry);
                bool turns = launches.Climb.NeedsTheWayOn
                    && TryResolveWindowEntry(transfer, transferSegments, plan, schedule, window, out goesOn, out _) && goesOn.Segments != null;
                return TryGetOrBuildPieceEntry(piece, set, plan, CombinePieceDigest(pieceDigest, transfer.Digest),
                    window, ground, null, null, out entry, launches.Climb,
                    launches.Climb.StayOrbitOf(launches.UndockShiftSeconds(window), turns ? AsTheShipGoesOn : (Func<OrbitSegment, OrbitSegment>)null));

                // An orbit flown at the recorded undock, turned as everything after it is.
                OrbitSegment AsTheShipGoesOn(OrbitSegment recorded)
                {
                    IReadOnlyList<OrbitSegment> one = new[] { recorded };
                    one = AimedExitOf(plan, schedule, window)?.Segments(string.Empty, one) ?? one;
                    return OrbitArrivalTurn.TurnPieceSurface(one, null, null, plan.LaunchBodies(launches.LaunchMoon), goesOn.DepartureTurnDeg, 0.0,
                        null, plan.MoonTurnEligible ? plan.MoonTurnAxis : null).Segments?[0] ?? one[0];
                }
            }
            if (!TryResolveWindowEntry(transfer, transferSegments, plan, schedule,
                    window, out CacheEntry transferEntry, out windowIndex)
                || transferEntry.Segments == null)
                return false;
            double psi = set.Use == LaterPieceUse.Launch
                ? transferEntry.DepartureTurnDeg : transferEntry.OrbitArrivalTurnDeg;
            if (psi == 0.0 || double.IsNaN(psi) || double.IsInfinity(psi))
                return false;
            return TryGetOrBuildPieceEntry(piece, set, plan, CombinePieceDigest(pieceDigest, transfer.Digest),
                windowIndex, psi, schedule.MoonLaunch?.LaunchMoon,
                set.Use == LaterPieceUse.Launch ? AimedExitOf(plan, schedule, window) : null, out entry);
        }

        /// <summary>The cache digest of a piece's window entry: the piece's own build-time digest
        /// mixed with the transfer member's (the piece's turn reads the transfer's window). Pure.</summary>
        internal static ulong CombinePieceDigest(ulong pieceDigest, ulong transferDigest)
            => (pieceDigest * 1099511628211UL) ^ transferDigest ^ 0x9E3779B97F4A7C15UL;

        private bool TryGetOrBuildPieceEntry(
            IPlaybackTrajectory piece, LaterPieceSet set, ReaimMissionPlan plan, ulong digest, long window,
            double psi, string launchMoon, AimedMoonExit exit, out CacheEntry entry, ClimbToStation climb = null, OrbitSegment? stayOrbit = null)
        {
            string pieceId = piece.RecordingId;
            var key = (pieceId, digest, window);
            if (cacheByKey.TryGetValue(key, out entry) && entry.Resolved)
            {
                entry.LastUse = ++useClock;
                cacheByKey[key] = entry;
                return true;
            }
            if (TryTakeFromTheGame(key, out entry))
                return true;
            if (failedBuilds.Contains(key))
            {
                entry = default(CacheEntry);
                return false;
            }

            bool launch = set.Use == LaterPieceUse.Launch;
            // From a moon, what the piece flew round that moon turns by the same angle.
            TurnedBodies turnBodies = climb != null ? climb.TurnedBodies : launch ? plan.LaunchBodies(launchMoon) : plan.ArrivalBodiesAt(window, psi);
            if (!launch)
                piece = AimedAtItsMoon(plan, window, piece, psi);
            string label = launch ? "launch piece" : "later piece";
            if (!OrbitArrivalTurn.PieceTurnHasRotationPeriod(set.Use, set.TargetRotationPeriodSeconds))
            {
                // Fail closed: a piece whose clock carries the turn, with no known day, is played faithful, never
                // turned with a zero wait (which would move its touchdown by psi).
                failedBuilds.Add(key);
                string skip =
                    $"{label} not turned: piece={pieceId} use={OrbitArrivalTurn.PieceUseToken(set.Use)} " +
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
            double holdDeltaSeconds = OrbitArrivalTurn.ClockCarriesTurn(set.Use)
                ? psi / 360.0 * set.TargetRotationPeriodSeconds
                : 0.0;
            double bodyFixedTurn;
            OrbitArrivalTurn.TurnedPieceSurface surface;
            try
            {
                bodyFixedTurn = OrbitArrivalTurn.PieceBodyFixedTurnDeg(
                    psi, holdDeltaSeconds, set.TargetRotationPeriodSeconds);
                // The playback turns a fall to the ground with the planet already (R4b), and the clock of
                // a launch or a landing carries that turn.
                string groundTailBody = OrbitArrivalTurn.ClockCarriesTurn(set.Use)
                    ? OrbitArrivalTurn.GroundTailBody(piece.TerminalStateValue, piece.OrbitSegments) : null;
                IReadOnlyList<OrbitSegment> segments =
                    exit?.Segments(pieceId, piece.OrbitSegments, groundTailBody) ?? piece.OrbitSegments;
                List<TrackSection> sections = exit?.Sections(pieceId, piece.TrackSections) ?? piece.TrackSections;
                List<TrajectoryPoint> points = exit?.Points(pieceId, piece.Points) ?? piece.Points;
                if (stayOrbit is OrbitSegment stay && climb.StayRecordings?.Contains(pieceId) == true)
                    ClimbStayOrbit.Put(stay, climb.BodyTurn, piece, ref segments, ref sections, ref points, climb.Moon != null);
                // The way up turns with the ground, whatever the departure turns about.
                surface = OrbitArrivalTurn.TurnPieceSurface(segments, sections, points,
                    turnBodies, psi, bodyFixedTurn, groundTailBody,
                    launch && plan.MoonTurnEligible && climb == null ? plan.MoonTurnAxis : null);
                if (exit != null)
                {
                    surface.TerminalExtraDegrees = exit.ExtraDegreesOn(piece.TerminalOrbitBody);
                    surface.TerminalTurn = exit.WholeTurnOn(piece.TerminalOrbitBody);
                }
                // What the turn leaves alone is still the aimed one.
                if (!ReferenceEquals(sections, piece.TrackSections))
                    surface.Sections = surface.Sections ?? sections;
                if (!ReferenceEquals(points, piece.Points))
                    surface.Points = surface.Points ?? points;
                // What is flown before a wait on the way reads its orbits by the live time (ClimbLeadSeconds), cuts and all.
                if (launch && climb == null && plan.ClockCuts != null && plan.ClockCuts.Count > 0)
                {
                    List<TrackSection> flown = surface.Sections ?? piece.TrackSections;
                    LeftBehindShips.RunOnOverTheCuts(plan.ClockCuts, ref surface.Segments, ref flown);
                    if (!ReferenceEquals(flown, piece.TrackSections))
                        surface.Sections = flown;
                }
                if (set.Use == LaterPieceUse.Landing)
                {
                    if (piece.IsDebris)
                        surface.Segments = OrbitArrivalTurn.EndsWhereItLeaves(surface.Segments, turnBodies);
                    bool missesTheNext = plan.MoonAimIn(window)?.MissesTheStation(psi) == true;
                    OrbitArrivalTurn.ReadRelativeOverTheGround(ref surface, piece.TrackSections, piece.Points,
                        section => plan.IsBesideTheArrivalStation(section, window, missesTheNext));
                }
            }
            catch (Exception ex)
            {
                RecordBuildFailure(key, ex);
                entry = default(CacheEntry);
                return false;
            }

            var ic = CultureInfo.InvariantCulture;
            string message =
                $"{label} turned: piece={pieceId} use={OrbitArrivalTurn.PieceUseToken(set.Use)} " +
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
                OrbitArrivalTurnDeg = launch ? 0.0 : psi,
                DepartureTurnDeg = launch ? psi : 0.0,
                PieceTurnDeg = psi,
                PieceTurnBodies = turnBodies,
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
