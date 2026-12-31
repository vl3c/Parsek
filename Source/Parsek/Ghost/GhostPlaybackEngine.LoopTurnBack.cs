using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Loop turn-back (todo LOOP-BODY-FIXED-PHASE-MISMATCH, owner ruling 2026-12-09): the engine
    // stamps every ghost state of a looping index (unit member, standalone loop, loop-synced
    // debris) with the loop's surface-coupled bodies and the frame's live UT before anything
    // positions it; every other index is stamped null, so non-loop playback is unchanged. The
    // positioner reads the stamp at each entry (GhostPlaybackLogic.BeginLoopTurnBackPlacement).
    internal partial class GhostPlaybackEngine
    {
        private readonly LoopTurnBackBodiesCache loopTurnBackCache =
            new LoopTurnBackBodiesCache();

        // The scope of the entry UpdatePlaybackEntry is driving: the bodies a state created during
        // its dispatch (CreatePendingSpawnState) is stamped with, and the live UT.
        private LoopTurnBackBodies loopTurnBackScopeBodies;
        private double loopTurnBackScopeLiveUT;
        private TurnedBodies turnedConicScopeBodies;
        // The landing-turn rider body of the entry (todo REAIM-LANDING-DROPPED-STAGE-TURN): set by
        // TryUpdateLoopSyncedDebris for a turned rider of a turned window, null otherwise. A state
        // created inside the entry is stamped with it (review C3: the stamp exists before the
        // first placement and the first distance query).
        private string landingRiderScopeBody;
        private double landingRiderScopeLiveUT = double.NaN;
        // The entry's coast lead (UpdateUnitMemberPlayback): a ghost created during a hold (a
        // load, a warp) takes it before its first placement, which would otherwise draw one
        // frame up to a lap away.
        private double coastLeadScopeSeconds;
        private LoopCircling circlingScope;
        private bool shadowSectionsScope;
        private readonly LoopCirclingLog circlingLog = new LoopCirclingLog("flight");
        // The launch-side loiter cut's shift of the entry (GhostPlaybackLogic.ResolveLaunchCutShiftSeconds),
        // so a state created inside it is placed right on its first frame. 0 on every other entry.
        private double launchCutScopeShiftSeconds;
        private LaunchCutClock launchCutScope;
        // The drawn member's own shift and start station while it renders (SetDrawnShiftScope): a ghost
        // built in that frame can be seen in it, and without them it stood where the planet had not turned
        // it yet. Null outside a render, where only the cut's shift counts.
        private double? drawnShiftScopeSeconds;
        private StartStationPhase startStationScope;

        /// <summary>
        /// True when index <paramref name="i"/> replays on a loop clock this frame: a Mission
        /// loop unit member, a standalone (Recordings-tab) loop, or a loop-synced debris whose
        /// parent loops either way. The same three gates UpdatePlaybackEntry dispatches on.
        /// </summary>
        private bool IsLoopDrivenIndex(int i, IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            if (traj == null)
                return false;
            if (currentLoopUnits.IsMember(i) || ShouldLoopPlayback(traj))
                return true;
            int parentIdx = traj.LoopSyncParentIdx;
            if (trajectories == null || parentIdx < 0 || parentIdx >= trajectories.Count)
                return false;
            return ShouldLoopPlayback(trajectories[parentIdx])
                || currentLoopUnits.OwnerByIndex.ContainsKey(parentIdx);
        }

        /// <summary>
        /// Opens the turn-back scope of one entry and stamps the index's live states (primary and
        /// overlap copies). Called once per entry before anything positions a ghost of it.
        /// </summary>
        private void BeginLoopTurnBackScope(
            int i, IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> trajectories, double liveUT)
        {
            loopTurnBackScopeBodies = IsLoopDrivenIndex(i, traj, trajectories)
                ? GhostPlaybackLogic.ResolveLoopTurnBackBodies(loopTurnBackCache, i, trajectories, currentLoopUnits, liveUT)
                : null;
            loopTurnBackScopeLiveUT = liveUT;
            turnedConicScopeBodies = Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(traj);
            // Every entry starts unstamped as a landing rider; TryUpdateLoopSyncedDebris stamps a
            // turned rider again once its parent clock has named the window.
            landingRiderScopeBody = null;
            coastLeadScopeSeconds = 0.0;
            circlingScope = null;
            shadowSectionsScope = false;
            dockedHoldScope = null;
            launchCutScopeShiftSeconds = 0.0;
            launchCutScope = null;
            ClearDrawnShiftScope();

            if (ghostStates.TryGetValue(i, out GhostPlaybackState primary))
            {
                GhostPlaybackLogic.StampLoopTurnBack(primary, loopTurnBackScopeBodies, liveUT, turnedConicScopeBodies);
                GhostPlaybackLogic.StampLandingTurnRider(primary, null, liveUT);
            }
            if (overlapGhosts.TryGetValue(i, out List<GhostPlaybackState> copies) && copies != null)
            {
                for (int k = 0; k < copies.Count; k++)
                {
                    GhostPlaybackLogic.StampLoopTurnBack(copies[k], loopTurnBackScopeBodies, liveUT, turnedConicScopeBodies);
                    GhostPlaybackLogic.StampLandingTurnRider(copies[k], null, liveUT);
                }
            }
        }

        /// <summary>Draws the entry's primary, live or built inside the scope, as at another live time.</summary>
        private void MoveLoopTurnBackLiveUT(GhostPlaybackState primary, double liveUT)
        {
            loopTurnBackScopeLiveUT = liveUT;
            if (primary != null)
                primary.loopTurnBackLiveUT = liveUT;
        }

        /// <summary>The turn-back bodies index <paramref name="index"/> was last driven with, null for one
        /// that does not replay on a loop clock.</summary>
        internal LoopTurnBackBodies LoopTurnBackBodiesOf(int index)
            => loopTurnBackCache.TryGet(index, out LoopTurnBackBodies bodies) ? bodies : null;

        private void EndLoopTurnBackScope()
        {
            loopTurnBackScopeBodies = null;
            turnedConicScopeBodies = default(TurnedBodies);
            landingRiderScopeBody = null;
            coastLeadScopeSeconds = 0.0;
            circlingScope = null;
            shadowSectionsScope = false;
            dockedHoldScope = null;
            launchCutScopeShiftSeconds = 0.0;
            launchCutScope = null;
            ClearDrawnShiftScope();
        }

        /// <summary>
        /// Opens the coast lead part of the entry's scope and stamps the entry's live primary
        /// state with it.
        /// </summary>
        private void SetCoastLeadScope(GhostPlaybackState primary, double leadSeconds)
        {
            coastLeadScopeSeconds = leadSeconds;
            if (primary != null)
                primary.coastLeadSeconds = leadSeconds;
        }

        /// <summary>
        /// Opens the circling part of the entry's scope (LoopInsert.Circling) for a member of
        /// <paramref name="unit"/> or the debris on its clock, drawn at <paramref name="loopUT"/>, and
        /// stamps the entry's live primary state with it. <paramref name="approachLeadSeconds"/> is
        /// the lead a station approach draws its carrier with, NaN without one.
        /// </summary>
        private void SetCirclingScope(
            int index, GhostPlaybackState primary, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit,
            double liveUT, double loopUT, double approachLeadSeconds = double.NaN)
        {
            GhostPlaybackLogic.TryGetCirclingOrbit(
                unit, traj, liveUT, loopUT, currentLoopUnits, index, out circlingScope, approachLeadSeconds);
            shadowSectionsScope = GhostPlaybackLogic.DrawsFromOwnSamples(unit, traj, liveUT, loopUT, currentLoopUnits);
            if (primary != null)
            {
                primary.circling = circlingScope;
                primary.shadowSections = shadowSectionsScope;
            }
            circlingLog.Note(traj?.RecordingId, circlingScope);
        }

        /// <summary>Carries a ghost just placed at the held recorded time round its circling orbit;
        /// nothing for any other ghost.</summary>
        private void CarryRoundCirclingOrbit(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT)
        {
            if (state?.circling != null && !state.anchorRetiredThisFrame)
                (positioner as ICirclingGhostPositioner)?.CarryRoundCirclingOrbit(index, traj, state, playbackUT);
        }

        /// <summary>Opens the scope of one member's render: the live state <paramref name="primary"/> and every
        /// state created inside it take the member's shift, its launch cut and its start station before anything
        /// places them.</summary>
        private void SetDrawnShiftScope(
            GhostPlaybackState primary, double shiftSeconds, LaunchCutClock launchCut, StartStationPhase startStation)
        {
            drawnShiftScopeSeconds = shiftSeconds;
            launchCutScope = launchCut;
            startStationScope = startStation;
            if (primary == null)
                return;
            primary.bodyFixedShiftSeconds = shiftSeconds;
            primary.launchCut = launchCut;
            primary.startStationPhase = startStation;
        }

        private void ClearDrawnShiftScope()
        {
            drawnShiftScopeSeconds = null;
            startStationScope = default(StartStationPhase);
        }

        /// <summary>
        /// Opens the landing-rider part of the entry's scope (todo REAIM-LANDING-DROPPED-STAGE-TURN)
        /// at the frame's live UT <paramref name="liveUT"/> and stamps the entry's live primary
        /// state with it. <paramref name="riderBody"/> null clears it.
        /// </summary>
        private void SetLandingRiderScope(GhostPlaybackState primary, string riderBody, double liveUT)
        {
            landingRiderScopeBody = riderBody;
            landingRiderScopeLiveUT = liveUT;
            GhostPlaybackLogic.StampLandingTurnRider(primary, riderBody, liveUT);
        }

        /// <summary>
        /// The body-fixed shift of a re-aimed loop's ghost at <paramref name="loopUT"/> past its cut
        /// parking orbit, or before the one it cuts at its target (0 elsewhere), opened as the entry's
        /// scope for a state created inside it. Logs once per copy when it first applies.
        /// </summary>
        private double LaunchCutShift(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, double loopUT, long cycle,
            bool secondGhost = false)
        {
            launchCutScope = unit.LaunchCutForCycle(cycle, i);
            double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, loopUT, cycle, i);
            launchCutScopeShiftSeconds = shift;
            if (shift != 0.0 && ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseOnChange(
                    "Engine",
                    (secondGhost ? "launch-cut-shift-second-" : "launch-cut-shift-")
                        + i.ToString(CultureInfo.InvariantCulture),
                    cycle.ToString(CultureInfo.InvariantCulture) + "|" + shift.ToString("R", CultureInfo.InvariantCulture),
                    (loopUT >= launchCutScope.ArrivalCut?.StartUT ? "target side before a cut parking orbit: #"
                        : shift < 0.0 ? "launch side after a cut parking orbit: #" : "launch side after a wait at the moon: #") + i.ToString(CultureInfo.InvariantCulture)
                        + " rec=" + (traj?.RecordingId ?? "?")
                        + " cycle=" + cycle.ToString(CultureInfo.InvariantCulture)
                        + " bodyFixedShift=" + shift.ToString("F1", CultureInfo.InvariantCulture)
                        + "s keeps the recorded samples on their orbit, loopUT="
                        + loopUT.ToString("F1", CultureInfo.InvariantCulture));
            return shift;
        }

        /// <summary>Stamps a state created inside the current entry's scope.</summary>
        private void StampNewStateLoopTurnBack(GhostPlaybackState state)
        {
            GhostPlaybackLogic.StampLoopTurnBack(state, loopTurnBackScopeBodies, loopTurnBackScopeLiveUT,
                turnedConicScopeBodies);
            GhostPlaybackLogic.StampLandingTurnRider(state, landingRiderScopeBody, landingRiderScopeLiveUT);
            if (state == null)
                return;
            state.coastLeadSeconds = coastLeadScopeSeconds;
            state.circling = circlingScope;
            state.shadowSections = shadowSectionsScope;
            state.dockedHold = dockedHoldScope;
            state.bodyFixedShiftSeconds = drawnShiftScopeSeconds ?? launchCutScopeShiftSeconds;
            state.launchCut = launchCutScope;
            state.startStationPhase = startStationScope;
        }
    }
}
