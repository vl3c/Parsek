using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    // Effective map orbit segments, orbit-renderer repair, per-frame line coverage accounting
    // and visible orbit bounds.
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// The stock icon set a ghost's orbit renderer shows while its conic is drawn: the vessel icon
        /// alone, as stock draws a vessel nobody selected. KSP 1.12.5 (decompiled): the field
        /// initializer of <c>OrbitRendererBase.drawIcons</c>, <c>Vessel.AttachPatchedConicsSolver</c> /
        /// <c>DetachPatchedConicsSolver</c> and <c>SpaceTracking.SetVessel</c> only ever write
        /// <c>OBJ</c> to a vessel's renderer; the Ap / Pe nodes need <c>OBJ_PE_AP</c> and the AN / DN
        /// nodes <c>ALL</c> (<c>ApNode_OnUpdateIcon</c>, <c>ANDNNodes_OnUpdateIcon</c>), which stock
        /// gives only to contract target orbits (<c>OrbitTargetRenderer.Setup</c>). A selected vessel's
        /// Ap / Pe come from its patched conic renderer, which a ghost never has.
        /// </summary>
        internal const OrbitRendererBase.DrawIcons GhostConicDrawIcons = OrbitRendererBase.DrawIcons.OBJ;

        // Resolves the OrbitSegment list the map orbit line / icon should follow for a committed
        // recording this frame: for a re-aim loop unit member that carries a heliocentric leg, the
        // per-window list with that leg RE-AIMED; otherwise the recorded segments. Applies to ANY member
        // of a re-aim unit (the resolver's heliocentric pre-check leaves launch / arrival / debris
        // members on the faithful path, since only the inertial-fixed heliocentric leg needs re-aiming).
        // The window is the drawn copy's at the LIVE <paramref name="liveCurrentUT"/>
        // (GhostPlaybackLogic.ResolveReaimWindow, the SAME one the flight engine takes), and the returned list is in recorded-span time, so
        // the caller searches it at the recorded-span effUT exactly as it would the recorded list.
        // Recording overload (tracking-station path).
        internal static List<OrbitSegment> ResolveEffectiveMapOrbitSegments(
            int committedIndex, Recording rec, double liveCurrentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
            => ResolveEffectiveMapOrbitSegments(
                committedIndex,
                rec != null ? rec.RecordingId : null,
                rec != null ? rec.OrbitSegments : null,
                liveCurrentUT,
                loopUnits);

        // Raw-pieces overload so the FLIGHT map path (ParsekPlaybackPolicy, which holds an
        // IPlaybackTrajectory, not a Recording) resolves the SAME re-aimed window list the tracking
        // station does. Both flight create + per-frame refresh and the tracking-station refresh must
        // draw the re-aimed transfer; the flight path previously read the recorded segments directly,
        // so its map orbit line pointed at the target's RECORDED position (wrong place in the target's
        // orbit). Returns the recorded list unchanged for every non-re-aim member / faithful window.
        internal static List<OrbitSegment> ResolveEffectiveMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
            => ResolveEffectiveMapOrbitSegments(
                committedIndex, recordingId, recorded, liveCurrentUT, loopUnits, out long _);

        // Window-exposing overload (Phase 8d re-aim Director wiring): forwards the resolver's synodic
        // WINDOW INDEX so the MapRender ShadowRenderDriver can key its chain cache on it (a window advance
        // changes the re-aimed geometry without changing the RECORDED OrbitSegments.Count, so the window is
        // the load-bearing cache discriminator). Reference-equality contract preserved exactly: a non-re-aim
        // member / declined window / no window (no copy yet, or the first copy before the loop anchor) returns
        // the RECORDED list UNCHANGED (Same reference)
        // with windowIndex = -1 (the caller's ReferenceEquals(effective, recorded) test at :6260 and the
        // ShadowRenderDriver's chainHasReaimedSegments flag both rely on this). A re-aimed window returns the
        // synthesized list with windowIndex set to the drawn copy's window. <paramref name="copyCycle"/> names
        // the copy a reader draws when it is not the primary (the early second ghost asks for its own).
        // A route ship that circles gets its circling list, also with windowIndex = -1: a cache key adds
        // CirclingDigest for it. A launch aimed at a moon on the way (MoonTurn.Bends) gets its own list, with
        // its cycle as the window.
        // A launch that leaves a real station on a coast aimed from it (StationLeaveCoast) gets that coast into whichever of
        // these lists it has; where that is the recorded one, with its cycle as the window too.
        internal static List<OrbitSegment> ResolveEffectiveMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, out long windowIndex,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            windowIndex = -1;
            if (string.IsNullOrEmpty(recordingId) || loopUnits == null)
                return recorded;
            if (!loopUnits.TryGetUnitForMember(committedIndex, out GhostPlaybackLogic.LoopUnit unit))
                return recorded;
            if (copyCycle == GhostPlaybackLogic.PrimaryCopyCycle
                && TryResolveCirclingSegments(
                    committedIndex, liveCurrentUT, loopUnits, out List<OrbitSegment> circling, out _, out _))
                return circling;
            List<OrbitSegment> flown = ResolveFlownMapOrbitSegments(
                committedIndex, recordingId, recorded, liveCurrentUT, unit, copyCycle, out windowIndex);
            List<OrbitSegment> leaving = GhostPlaybackLogic.PathChangeOf(loopUnits, committedIndex, liveCurrentUT, copyCycle)?.OrbitsOf(flown);
            long launch = GhostPlaybackLogic.ResolveReaimWindow(unit, liveCurrentUT, copyCycle);
            leaving = GhostPlaybackLogic.WayOutOf(loopUnits, unit, recordingId, leaving ?? flown, launch)?.Orbits ?? leaving;
            if (leaving == null || ReferenceEquals(leaving, flown))
                return flown;
            if (windowIndex < 0 && !GhostPlaybackLogic.TryResolveCycle(unit, liveCurrentUT, copyCycle, out windowIndex))
                return flown;
            return leaving;
        }

        // The same without the coast from a real station.
        private static List<OrbitSegment> ResolveFlownMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded, double liveCurrentUT,
            in GhostPlaybackLogic.LoopUnit unit, long copyCycle, out long windowIndex)
        {
            windowIndex = -1;
            if (unit.DrawsEachLaunch)
            {
                windowIndex = GhostPlaybackLogic.ResolveReaimWindow(unit, liveCurrentUT, copyCycle);
                return unit.PathOf(windowIndex)?.OrbitsOf(committedIndex, recorded) ?? recorded;
            }
            if (GhostPlaybackLogic.TryGetAimedLaunch(
                    unit, liveCurrentUT, copyCycle, out IAimedLaunch aim, out double offsetSeconds, out long aimedCycle)
                && aim.TryGetAimedSegments(recordingId, recorded, offsetSeconds, out List<OrbitSegment> aimed, out _))
            {
                windowIndex = aimedCycle;
                return aimed;
            }
            if (!unit.IsReaim)
                return recorded;
            long drawnWindow = GhostPlaybackLogic.ResolveReaimWindow(unit, liveCurrentUT, copyCycle);
            if (Parsek.Reaim.ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    unit.ResolveReaimMemberKey(recordingId, recorded),
                    recorded, unit.ReaimPlan.Value, unit.ReaimSchedule.Value,
                    drawnWindow, out List<OrbitSegment> reaimed, out long resolvedWindow))
            {
                windowIndex = resolvedWindow;
                LogMapEffectiveSegments(committedIndex, "RE-AIMED", reaimed, unit.ReaimPlan.Value.CommonAncestor);
                return reaimed;
            }
            // A later piece of the turned arrival's vessel line (W1 step D) or a launch piece of a
            // turned departure: only on a unit with a piece set switched on; else the recorded list,
            // unchanged.
            if (unit.ReaimPlan.Value.SubstitutesPieces && unit.LaterPieceTransferSegments != null
                && Parsek.Reaim.ReaimPlaybackResolver.Shared.TryResolvePieceWindowSegments(
                    unit.ResolveReaimMemberKey(unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments),
                    unit.LaterPieceTransferSegments, recordingId, unit.ReaimPlan.Value, unit.ReaimSchedule.Value,
                    drawnWindow, out List<OrbitSegment> turnedPiece, out long pieceWindow))
            {
                windowIndex = pieceWindow;
                LogMapEffectiveSegments(committedIndex, "PIECE-TURNED", turnedPiece, unit.ReaimPlan.Value.CommonAncestor);
                return turnedPiece;
            }
            LogMapEffectiveSegments(committedIndex, "RECORDED-resolver-miss", recorded, unit.ReaimPlan.Value.CommonAncestor);
            return recorded; // no heliocentric leg / window miss / pre-first-window -> faithful (windowIndex = -1)
        }

        /// <summary>The answer of <see cref="AimedOrbitAt"/> for a launch on orbits of its own that has none at a time where
        /// the recorded one would place the marker, far from it: the marker keeps to the samples. It names no body.</summary>
        internal static readonly OrbitSegment NoOrbitOfItsOwn = default(OrbitSegment);

        /// <summary>
        /// The orbit the drawn launch of member <paramref name="committedIndex"/> flies at recorded time
        /// <paramref name="sampleUT"/> when that launch is aimed again and has an orbit there: the one the map
        /// line and the flight ghost take, whatever was recorded. A plain marker reads it before the recorded
        /// samples, which lie on the path the recorded flight took (todo MAP-MARKER-OFF-THE-AIMED-COAST).
        /// <paramref name="copyCycle"/> is an overlapping copy's own launch. Null for every launch drawn as
        /// recorded, and where the aimed one has no orbit (a climb, a burn, a landing), which is drawn from the
        /// samples. A ship that circles between burns answers null: its marker is carried round that orbit
        /// by the loop turn-back (<see cref="LoopTurnBack.Circling"/>). Where only the recorded flight has an orbit over a
        /// moment its samples left out, the answer is <see cref="NoOrbitOfItsOwn"/>.
        /// </summary>
        internal static OrbitSegment? AimedOrbitAt(
            int committedIndex, Recording rec, double sampleUT, double liveUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            if (rec == null || loopUnits == null
                || !GhostPlaybackLogic.DrawsOwnOrbits(loopUnits, committedIndex))
                return null;
            List<OrbitSegment> drawn = ResolveEffectiveMapOrbitSegments(
                committedIndex, rec.RecordingId, rec.OrbitSegments, liveUT, loopUnits, out long _, copyCycle);
            if (drawn == null || ReferenceEquals(drawn, rec.OrbitSegments)
                || (copyCycle == GhostPlaybackLogic.PrimaryCopyCycle
                    && GhostPlaybackLogic.TryGetCirclingOrbit(committedIndex, rec, liveUT, sampleUT, loopUnits, out LoopCircling _)))
                return null;
            return AimedOrbitAmong(rec, drawn, sampleUT, GhostPlaybackLogic.OrbitsLeftOnOf(loopUnits, committedIndex, rec, liveUT, copyCycle));
        }

        /// <summary><see cref="AimedOrbitAt"/> of a launch of <paramref name="rec"/> on the orbits <paramref name="drawn"/>, which
        /// begins its ways down on <paramref name="leftOn"/> (<see cref="OrbitAcrossShortHole.LeftOnOf"/>). Pure.</summary>
        internal static OrbitSegment? AimedOrbitAmong(Recording rec, List<OrbitSegment> drawn, double sampleUT, List<OrbitSegment> leftOn = null)
        {
            int i = TrajectoryMath.FindOrbitSegmentIndex(drawn, sampleUT);
            if (i >= 0)
                return TrajectoryMath.HasUsableOrbitSegmentElements(drawn[i]) ? drawn[i] : (OrbitSegment?)null;
            // Over a moment the recording left out beside that orbit too.
            if (OrbitAcrossShortHole.TryFind(rec.TrackSections, drawn, sampleUT, out OrbitSegment acrossHole, out _, out int beside, leftOn,
                    PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT(rec))
                && !ShortCheckpointBridge.IsShortCheckpointBridge(rec.TrackSections, beside))
                return OrbitAcrossShortHole.OnTheMap(acrossHole, rec.TrackSections, beside, sampleUT);
            return OrbitAcrossShortHole.TryFind(rec, sampleUT, out _, out _, out _) ? NoOrbitOfItsOwn : (OrbitSegment?)null;
        }

        /// <summary>
        /// The re-aimed segment list of committed member <paramref name="committedIndex"/> when its
        /// window this frame turned its target conics by psi, for a landing or for an arrival that stays
        /// in orbit (<c>ReaimPlaybackResolver.LandingTurnSectionsBodies</c>), with
        /// the target (and the moon of it the flight ends at) in <paramref name="targetBodies"/>; null (and no bodies) for every other
        /// member and window. The polyline's conic anchor brackets a target-body leg with this list,
        /// so the leg meets the turned conics the map draws instead of the recorded ones (todo
        /// MAP-REAIM-LANDING-LEG-UNTURNED, REAIM-MAP-LEG-TURN-LEFTOVERS). The window is the one the map draws
        /// (<see cref="ResolveEffectiveMapOrbitSegments(int, string, List{OrbitSegment}, double, GhostPlaybackLogic.LoopUnitSet, out long)"/>'s
        /// resolver read) and its decision is the cached entry every reader shares.
        /// </summary>
        internal static List<OrbitSegment> ResolveLandingTurnedMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, out TurnedBodies targetBodies,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
            => WithLeave(ResolveFlownLandingTurnedMapOrbitSegments(
                committedIndex, recordingId, recorded, liveCurrentUT, loopUnits, out targetBodies, copyCycle),
                loopUnits, committedIndex, liveCurrentUT, copyCycle);

        private static List<OrbitSegment> ResolveFlownLandingTurnedMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, out TurnedBodies targetBodies,
            long copyCycle)
        {
            targetBodies = default(TurnedBodies);
            if (string.IsNullOrEmpty(recordingId) || recorded == null || loopUnits == null)
                return null;
            if (!loopUnits.TryGetUnitForMember(committedIndex, out GhostPlaybackLogic.LoopUnit unit)
                || !unit.IsReaim || !unit.ReaimPlan.HasValue || !unit.ReaimSchedule.HasValue)
                return null;
            Parsek.Reaim.ReaimMissionPlan plan = unit.ReaimPlan.Value;
            if (!Parsek.Reaim.ReaimPlaybackResolver.MayTurnArrival(plan))
                return null;
            long drawnWindow = GhostPlaybackLogic.ResolveReaimWindow(unit, liveCurrentUT, copyCycle);
            Parsek.Reaim.ReaimMemberKey key = unit.ResolveReaimMemberKey(recordingId, recorded);
            Parsek.Reaim.ReaimPlaybackResolver resolver = Parsek.Reaim.ReaimPlaybackResolver.Shared;
            List<OrbitSegment> turnedPiece = ResolveLandingTurnedPieceSegments(
                unit, plan, resolver, recordingId, drawnWindow, out TurnedBodies pieceBodies);
            if (turnedPiece != null)
            {
                targetBodies = pieceBodies;
                return turnedPiece;
            }
            if (!resolver.TryResolveWindowSegments(
                    key, recorded, plan, unit.ReaimSchedule.Value,
                    drawnWindow, out List<OrbitSegment> reaimed, out long window)
                || reaimed == null
                || !resolver.TryGetWindowDecision(
                    key, recorded, plan, unit.ReaimSchedule.Value, window,
                    out Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision))
                return null;
            TurnedBodies bodies = Parsek.Reaim.ReaimPlaybackResolver.LandingTurnSectionsBodies(
                plan, window, decision.OrbitArrivalTurnDeg, decision.CaptureShiftSeconds);
            if (bodies.IsNone)
                return null;
            targetBodies = bodies;
            return reaimed;
        }

        /// <summary>
        /// The launch end's twin of <see cref="ResolveLandingTurnedMapOrbitSegments"/>: the drawn
        /// segment list of member <paramref name="committedIndex"/> when its window turned its launch
        /// orbits by psiD (<c>OrbitDepartureTurn</c>), with the launch planet in
        /// <paramref name="launchBodies"/> (and the launch moon, on a flight that starts at one, whose
        /// orbits turn with it); null (and no bodies) for every other member and window, and
        /// for all of them while the switch is off. A launch burn's line is anchored to the orbits
        /// either side of it, so it must read the turned ones or it swings psiD off them. A window can
        /// turn both ends: the two lists are then the same one, asked for with two bodies.
        /// </summary>
        internal static List<OrbitSegment> ResolveLaunchTurnedMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
            out TurnedBodies launchBodies,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
            => WithLeave(ResolveFlownLaunchTurnedMapOrbitSegments(
                committedIndex, recordingId, recorded, liveCurrentUT, loopUnits, out launchBodies, copyCycle),
                loopUnits, committedIndex, liveCurrentUT, copyCycle);

        private static List<OrbitSegment> ResolveFlownLaunchTurnedMapOrbitSegments(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
            out TurnedBodies launchBodies,
            long copyCycle)
        {
            launchBodies = default(TurnedBodies);
            if (string.IsNullOrEmpty(recordingId) || recorded == null || loopUnits == null
                || !loopUnits.TryGetUnitForMember(committedIndex, out GhostPlaybackLogic.LoopUnit unit))
                return null;
            if (unit.DrawsEachLaunch)
            {
                launchBodies.AllBut = unit.AimedRootBody;
                return ResolveEffectiveMapOrbitSegments(
                    committedIndex, recordingId, recorded, liveCurrentUT, loopUnits, out _, copyCycle);
            }
            if (!Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn
                || !unit.IsReaim || !unit.ReaimPlan.HasValue || !unit.ReaimSchedule.HasValue)
                return null;
            Parsek.Reaim.ReaimMissionPlan plan = unit.ReaimPlan.Value;
            if (!plan.DepartureTurnEligible && !plan.MoonTurnEligible)
                return null;
            long window = GhostPlaybackLogic.ResolveReaimWindow(unit, liveCurrentUT, copyCycle);
            Parsek.Reaim.ReaimPlaybackResolver resolver = Parsek.Reaim.ReaimPlaybackResolver.Shared;
            List<OrbitSegment> turned;
            if (plan.TryGetSubstitutedPiece(recordingId, out Parsek.Reaim.LaterPieceSet set, out _, out _))
            {
                if (set.Use != Parsek.Reaim.LaterPieceUse.Launch || unit.LaterPieceTransferSegments == null
                    || string.IsNullOrEmpty(unit.LaterPieceTransferRecordingId)
                    || !resolver.TryResolvePieceWindowSegments(
                        unit.ResolveReaimMemberKey(unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments),
                        unit.LaterPieceTransferSegments, recordingId, plan, unit.ReaimSchedule.Value,
                        window, out turned, out long _))
                    return null;
            }
            else
            {
                Parsek.Reaim.ReaimMemberKey key = unit.ResolveReaimMemberKey(recordingId, recorded);
                if (!resolver.TryResolveWindowSegments(
                        key, recorded, plan, unit.ReaimSchedule.Value, window, out turned, out long _)
                    || !resolver.TryGetWindowDecision(
                        key, recorded, plan, unit.ReaimSchedule.Value, window,
                        out Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision)
                    || decision.DepartureTurnDeg == 0.0)
                    return null;
            }
            launchBodies = plan.LaunchBodies(unit.MoonLaunch?.LaunchMoon);
            return turned;
        }

        private static List<OrbitSegment> WithLeave(
            List<OrbitSegment> flown, GhostPlaybackLogic.LoopUnitSet loopUnits, int committedIndex, double liveUT, long copyCycle)
            => flown == null ? null
                : GhostPlaybackLogic.PathChangeOf(loopUnits, committedIndex, liveUT, copyCycle)?.OrbitsOf(flown) ?? flown;

        // A switched-on later piece of an arrival-turned window (W1 step E2): its turned segment list
        // and the target body, read from the TRANSFER member's window decision (the piece turns by
        // that window's psi), so the polyline anchors a piece's target-body legs on the turned conics
        // the map draws, not on its recorded ones (the MAP-REAIM-LANDING-LEG-UNTURNED class, for
        // pieces). Null for a member that is not a switched-on piece, a faithful window or a miss.
        private static List<OrbitSegment> ResolveLandingTurnedPieceSegments(
            GhostPlaybackLogic.LoopUnit unit, Parsek.Reaim.ReaimMissionPlan plan,
            Parsek.Reaim.ReaimPlaybackResolver resolver, string recordingId, long drawnWindow,
            out TurnedBodies targetBodies)
        {
            targetBodies = default(TurnedBodies);
            Parsek.Reaim.LaterPieceSet pieces = plan.LaterPieces;
            if (pieces == null || !pieces.SwitchOn || unit.LaterPieceTransferSegments == null
                || string.IsNullOrEmpty(unit.LaterPieceTransferRecordingId)
                || !pieces.TryGetSubstitutedPiece(recordingId, out ulong _))
                return null;
            Parsek.Reaim.ReaimMemberKey transferKey = unit.ResolveReaimMemberKey(
                unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments);
            if (!resolver.TryResolvePieceWindowSegments(
                    transferKey, unit.LaterPieceTransferSegments, recordingId, plan, unit.ReaimSchedule.Value,
                    drawnWindow, out List<OrbitSegment> turned, out long window)
                || turned == null
                || !resolver.TryGetWindowDecision(
                    transferKey, unit.LaterPieceTransferSegments, plan, unit.ReaimSchedule.Value, window,
                    out Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision))
                return null;
            TurnedBodies bodies = Parsek.Reaim.ReaimPlaybackResolver.LandingTurnSectionsBodies(
                plan, window, decision.OrbitArrivalTurnDeg, decision.CaptureShiftSeconds);
            if (bodies.IsNone)
                return null;
            targetBodies = bodies;
            return turned;
        }

        /// <summary>
        /// The segment list one copy's own window draws, for a map vessel that is not the primary (the
        /// early-launching next copy, a cycle ahead of the slot): the re-aimed or turned list of ITS
        /// window, or null when that copy flies the recorded list (a non-re-aim member, a declined
        /// window, no window). Its orbit and its line then agree, as the primary's do.
        /// </summary>
        internal static List<OrbitSegment> ResolveCopyWindowSegments(
            int committedIndex, Recording rec, double liveCurrentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, long copyCycle)
        {
            if (rec == null)
                return null;
            List<OrbitSegment> own = ResolveEffectiveMapOrbitSegments(
                committedIndex, rec.RecordingId, rec.OrbitSegments, liveCurrentUT, loopUnits, out long _, copyCycle);
            return ReferenceEquals(own, rec.OrbitSegments) ? null : own;
        }

        /// <summary>
        /// The segment a copy's map vessel is seeded with: <paramref name="recordedSegment"/> when the
        /// copy flies the recorded list (<paramref name="copyWindowSegments"/> null), else the one of its
        /// own window's list covering <paramref name="sampleUT"/>. False in a gap of that list (the
        /// caller creates and re-seeds nothing, as the primary does in its trim gaps). Pure.
        /// </summary>
        internal static bool TrySelectCopyWindowSegment(
            List<OrbitSegment> copyWindowSegments, double sampleUT, OrbitSegment recordedSegment,
            out OrbitSegment segment)
        {
            segment = recordedSegment;
            if (copyWindowSegments == null)
                return true;
            OrbitSegment? own = TrajectoryMath.FindOrbitSegmentForMapDisplay(copyWindowSegments, sampleUT);
            if (!own.HasValue)
                return false;
            segment = own.Value;
            return true;
        }

        // Re-aim covering-segment substitution for the FLIGHT create paths: when a Segment-source map
        // ghost is about to be created for a re-aim owner, swap the recorded covering segment for the
        // re-aimed one (transfer elements aimed at the target's CURRENT position, trimmed to the
        // interplanetary span). Returns FALSE (and the caller must NOT create the ghost) when the member
        // is a re-aim owner whose re-aimed list has NO covering segment at <paramref name="sampleUT"/> -
        // a TRIM GAP between a recorded body-relative leg (escape / capture) and the trimmed transfer, or
        // a window the resolver declined. Falling back to the recorded segment there (the old behavior)
        // re-created the ghost from the recorded sub-segments at random orbit positions while the
        // per-frame refresh kept removing it (the create/destroy icon flicker at the SOI boundaries).
        // Returns TRUE with the caller's recorded segment unchanged for a non-re-aim member / faithful
        // window (effective list reference-identical to the recorded one). <paramref name="liveCurrentUT"/>
        // maps the synodic window; <paramref name="sampleUT"/> is the recorded-span effUT searched at.
        internal static bool TryResolveReaimedCoveringSegment(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            double liveCurrentUT, double sampleUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, OrbitSegment recordedSegment,
            out OrbitSegment segment)
        {
            List<OrbitSegment> effective = ResolveEffectiveMapOrbitSegments(
                committedIndex, recordingId, recorded, liveCurrentUT, loopUnits);
            if (effective == null || ReferenceEquals(effective, recorded))
            {
                segment = recordedSegment; // non-re-aim / faithful window: keep the recorded segment
                return true;
            }
            OrbitSegment? coveringReaimed = TrajectoryMath.FindOrbitSegmentForMapDisplay(effective, sampleUT);
            if (coveringReaimed.HasValue)
            {
                segment = coveringReaimed.Value;
                return true;
            }
            segment = recordedSegment;
            return false; // re-aim owner in a trim gap -> caller keeps the ghost hidden (no create)
        }

        // Diagnostic: log whether the map got the RE-AIMED or RECORDED segments, plus the heliocentric
        // (common-ancestor) leg's sma + count, so a map line still on the recorded transfer (wrong place in
        // the target's orbit) is caught. The re-aimed list has one synthesized common-ancestor segment (two when folded); the
        // recorded list has the original (typically several). Verbose, rate-limited per member.
        private static void LogMapEffectiveSegments(int idx, string kind, List<OrbitSegment> segs, string ancestor)
        {
            // Runs per re-aim member on every reseed: with verbose off it formats nothing, and the
            // composed key is built once per member.
            if (segs == null || !ParsekLog.IsVerboseEnabled)
                return;
            int helioCount = 0;
            double firstHelioSma = double.NaN;
            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i].bodyName == ancestor)
                {
                    if (helioCount == 0) firstHelioSma = segs[i].semiMajorAxis;
                    helioCount++;
                }
            }
            ParsekLog.VerboseRateLimitedComposed("ReaimSeam", MapEffectiveSegmentsLogKeys.Get(idx),
                new MapEffectiveSegmentsLine
                {
                    Kind = kind,
                    Member = idx,
                    SegmentCount = segs.Count,
                    HelioCount = helioCount,
                    FirstHelioSma = firstHelioSma,
                },
                MapEffectiveSegmentsFormatter, 2.0);
        }

        private static readonly LogKeyCache<int> MapEffectiveSegmentsLogKeys = new LogKeyCache<int>(
            "ReaimSeam", i => "map-eff-" + i.ToString(CultureInfo.InvariantCulture));

        private struct MapEffectiveSegmentsLine
        {
            public string Kind;
            public int Member;
            public int SegmentCount;
            public int HelioCount;
            public double FirstHelioSma;
        }

        private static readonly Func<MapEffectiveSegmentsLine, string> MapEffectiveSegmentsFormatter =
            l => string.Format(CultureInfo.InvariantCulture,
                "map effective segments: {0} member={1} segs={2} helioSegs={3} firstHelioSma={4:F0}",
                l.Kind, l.Member, l.SegmentCount, l.HelioCount, l.FirstHelioSma);

        // MAP/TS TRAJECTORY DIAGNOSTIC: the covering OrbitSegment the map icon + orbit line follow for this
        // member THIS frame, logged ON CHANGE (keyed per member+scene) so the reader sees discrete transition
        // events rather than per-frame spam. This is the chokepoint that decides "inside Kerbin SOI" (a
        // Kerbin-bodied segment) vs "heliocentric" (the Sun-bodied transfer). It catches: the SOI-exit blink
        // (body flip-flops Kerbin<->Sun back and forth => rapid alternating lines), the orbit line going dark
        // (covered -> GAP(no-segment)), and the Segment<->StateVector route flip. A reader greps tag MapTraj
        // for one member to see the exact sequence of what the map drew. <paramref name="scene"/> = "TS" or
        // "FLIGHT". Pairs with the gated MapRenderProbe (which subsumed the old icon-pos-delta stall
        // diagnostic) and the existing "SOI change" orbit-line log.
        internal static void LogMapCoveringSegmentChange(
            string scene, int idx, double effUT, OrbitSegment? coveringSegment,
            bool segmentCoversEffUT, bool isStateVector, int effectiveSegmentCount)
        {
            // With verbose off, the 3-4 string.Formats below are pure waste per reseeded index —
            // and the flight reseed now runs up to once per frame at extreme warp (warp-scaled
            // cadence). Skipping also skips the on-change registration: on enabling verbose
            // mid-scene the next call registers as a change and emits once, which is fine for a
            // transition diagnostic.
            if (!ParsekLog.IsVerboseEnabled)
                return;
            string coveringBody = coveringSegment.HasValue
                ? (coveringSegment.Value.bodyName ?? "(null)")
                : "GAP(no-segment)";
            // The on-change state key includes the covering segment's start UT (coarse, whole-second)
            // so a same-body segment->segment advance (several consecutive Kerbin-frame segments, or a
            // same-body carry stepping to the next segment) registers as a CHANGE. Without it the key
            // body|covered|source stays constant across same-body advances and the transition - the exact
            // thing this diagnostic exists to trace - would never log. Segment startUT is a fixed
            // per-segment value, so F0 introduces no float-jitter churn. The identity is built once per
            // (scene, member) and the state key only when its inputs change; the message (with the
            // segment span) is formatted only when the line is written.
            var identityKey = (scene, idx);
            var stateInputs = new CoveringSegmentStateInputs(
                coveringBody, segmentCoversEffUT, isStateVector,
                coveringSegment.HasValue, coveringSegment.HasValue ? coveringSegment.Value.startUT : 0.0);
            ParsekLog.VerboseOnChangeComposed("MapTraj",
                CoveringSegmentLogKeys.Get(identityKey),
                CoveringSegmentLogKeys.Memo(identityKey, stateInputs, CoveringSegmentStateKeyBuilder),
                new CoveringSegmentLine
                {
                    Scene = scene,
                    Member = idx,
                    EffUT = effUT,
                    CoveringBody = coveringBody,
                    Covered = segmentCoversEffUT,
                    IsStateVector = isStateVector,
                    EffectiveSegmentCount = effectiveSegmentCount,
                    Segment = coveringSegment,
                },
                CoveringSegmentFormatter);
        }

        private static readonly LogKeyCache<(string scene, int idx)> CoveringSegmentLogKeys =
            new LogKeyCache<(string scene, int idx)>("MapTraj",
                k => string.Format(CultureInfo.InvariantCulture, "covering-{0}-{1}", k.scene, k.idx));

        /// <summary>The inputs of the covering-segment on-change state key.</summary>
        internal readonly struct CoveringSegmentStateInputs : IEquatable<CoveringSegmentStateInputs>
        {
            internal readonly string CoveringBody;
            internal readonly bool Covered;
            internal readonly bool IsStateVector;
            internal readonly bool HasSegment;
            internal readonly double SegmentStartUT;

            internal CoveringSegmentStateInputs(
                string coveringBody, bool covered, bool isStateVector, bool hasSegment, double segmentStartUT)
            {
                CoveringBody = coveringBody;
                Covered = covered;
                IsStateVector = isStateVector;
                HasSegment = hasSegment;
                SegmentStartUT = segmentStartUT;
            }

            public bool Equals(CoveringSegmentStateInputs other) =>
                string.Equals(CoveringBody, other.CoveringBody, StringComparison.Ordinal)
                && Covered == other.Covered
                && IsStateVector == other.IsStateVector
                && HasSegment == other.HasSegment
                && SegmentStartUT.Equals(other.SegmentStartUT);

            public override bool Equals(object obj) =>
                obj is CoveringSegmentStateInputs other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = CoveringBody != null ? StringComparer.Ordinal.GetHashCode(CoveringBody) : 0;
                    h = (h * 397) ^ (Covered ? 1 : 0);
                    h = (h * 397) ^ (IsStateVector ? 2 : 0);
                    h = (h * 397) ^ (HasSegment ? 4 : 0);
                    return (h * 397) ^ SegmentStartUT.GetHashCode();
                }
            }
        }

        /// <summary>The covering-segment on-change state key: body|covered|source|segment start (F0).</summary>
        internal static string BuildCoveringSegmentStateKey(CoveringSegmentStateInputs inputs)
        {
            string source = inputs.IsStateVector ? "StateVector" : "Segment";
            string segKey = inputs.HasSegment
                ? inputs.SegmentStartUT.ToString("F0", CultureInfo.InvariantCulture)
                : "none";
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}",
                inputs.CoveringBody, inputs.Covered, source, segKey);
        }

        private static readonly Func<CoveringSegmentStateInputs, string> CoveringSegmentStateKeyBuilder =
            BuildCoveringSegmentStateKey;

        internal struct CoveringSegmentLine
        {
            public string Scene;
            public int Member;
            public double EffUT;
            public string CoveringBody;
            public bool Covered;
            public bool IsStateVector;
            public int EffectiveSegmentCount;
            public OrbitSegment? Segment;
        }

        internal static readonly Func<CoveringSegmentLine, string> CoveringSegmentFormatter = l =>
        {
            string source = l.IsStateVector ? "StateVector" : "Segment";
            string segSpan = l.Segment.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "[{0:F1},{1:F1}] sma={2:F0} ecc={3:F3}",
                    l.Segment.Value.startUT, l.Segment.Value.endUT,
                    l.Segment.Value.semiMajorAxis, l.Segment.Value.eccentricity)
                : "n/a";
            return string.Format(CultureInfo.InvariantCulture,
                "{0} covering-segment CHANGED: member={1} effUT={2:F1} body={3} covered={4} source={5} " +
                "effSegs={6} seg={7}",
                l.Scene, l.Member, l.EffUT, l.CoveringBody, l.Covered, source, l.EffectiveSegmentCount, segSpan);
        };

        /// <summary>
        /// Puts the ghost map vessels of the Tracking Station back into the vessel table. Parsek creates
        /// them before stock's <c>SpaceTracking.Start</c> (its Awake prefix, or
        /// <c>ParsekTrackingStation.Start</c>), and that Start loads the save, which empties the three
        /// tables (decompiled KSP 1.12.5: <c>GamePersistence.LoadGame</c> calls
        /// <c>FlightGlobals.ClearpersistentIdDictionaries</c>) and leaves the vessels alone. Called by the
        /// <c>buildVesselsList</c> prefix, which that Start runs right after the load. Returns the rows added.
        /// </summary>
        internal static int RefillVesselIdTable()
        {
            if (ParsekProcess.IsApplicationQuitting)
                return 0;
            int added = RefillVesselIdTableCore();
            if (added > 0)
                ParsekLog.Info(Tag, FormatVesselIdRefill(added));
            return added;
        }

        internal static string FormatVesselIdRefill(int added)
            => "Ghost map vessels put back into KSP's vessel id table: added="
                + added.ToString(ic)
                + " (the Tracking Station's own save load emptied it)";

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int RefillVesselIdTableCore()
        {
            if (FlightGlobals.fetch == null || ghostMapVesselPids.Count == 0)
                return 0;
            int added = 0;
            foreach (Vessel vessel in FlightGlobals.Vessels)
                if (vessel != null && IsGhostMapVessel(vessel.persistentId)
                    && VesselIdTables.AddIfMissing(FlightGlobals.PersistentVesselIds, vessel.persistentId, vessel))
                    added++;
            return added;
        }

        /// <summary>
        /// Ensure all tracked ghost vessels have mapObject and orbitRenderer.
        /// During SpaceTracking.Awake prefix, MapView.fetch may not be initialized yet
        /// (Unity doesn't guarantee Awake ordering), causing Vessel.AddOrbitRenderer()
        /// to silently skip creation. This method calls AddOrbitRenderer via Traverse
        /// on ghosts missing their renderer. Must be called after all Awake methods
        /// complete (e.g., from a buildVesselsList Prefix or from Start). (#195)
        ///
        /// <para>The repair is skipped while the application is quitting: Unity's quit
        /// teardown runs every vessel's <c>OnDestroy</c>, which fires stock
        /// <c>onVesselDestroy</c>, SpaceTracking rebuilds its list, and the buildVesselsList
        /// Prefix lands here for ghosts that are themselves being destroyed. Rebuilding their
        /// MapObject then throws inside stock (<c>MapObject.Awake</c> /
        /// <c>FlightGlobals.ActiveVessel</c>) with Parsek frames on the stack, and the
        /// repaired renderer would not outlive the teardown anyway. The quit latch is what
        /// covers that observed NRE. The repair is also skipped while
        /// <see cref="RemoveAllGhostVessels"/>'s Die loop is on the stack, which guards only
        /// synchronous re-entry during the loop: <c>Die()</c> defers the destroy, so the
        /// <c>onVesselDestroy</c> rebuilds it causes run after the loop, outside that scope
        /// (see <see cref="removeAllGhostVesselsDepth"/>).</para>
        /// </summary>
        internal static int EnsureGhostOrbitRenderers()
        {
            string skipReason = ResolveEnsureOrbitRenderersSkipReason(
                ParsekProcess.IsApplicationQuitting,
                IsRemoveAllGhostVesselsInProgress);
            if (skipReason != null)
            {
                int tracked = vesselsByChainPid.Count + vesselsByRecordingIndex.Count;
                ParsekLog.VerboseRateLimited(Tag,
                    "ensure-orbit-renderers-skip|" + skipReason,
                    string.Format(ic,
                        "EnsureGhostOrbitRenderers: skipped repair reason={0} trackedGhosts={1} " +
                        "(a ghost repaired now is destroyed by the same teardown)",
                        skipReason, tracked),
                    5.0);
                return 0;
            }

            return RepairGhostOrbitRenderersCore();
        }

        // Every live-Unity read of the repair lives here, behind NoInlining, so the skip guard
        // above stays callable headless (the runtime resolves Unity ECalls when it compiles the
        // method that names them).
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int RepairGhostOrbitRenderersCore()
        {
            if (MapView.fetch == null)
            {
                ParsekLog.Warn(Tag, "EnsureGhostOrbitRenderers: MapView.fetch is null — cannot create orbit renderers");
                return 0;
            }

            // Collect unique ghost vessels from both dictionaries
            var ghosts = new HashSet<Vessel>();
            foreach (var v in vesselsByChainPid.Values)
                if (v != null) ghosts.Add(v);
            foreach (var v in vesselsByRecordingIndex.Values)
                if (v != null) ghosts.Add(v);

            int fixedCount = 0;
            foreach (var v in ghosts)
            {
                bool needsMapObj = v.mapObject == null;
                bool needsRenderer = v.orbitRenderer == null;

                if (!needsMapObj && !needsRenderer)
                    continue;

                // Call the private AddOrbitRenderer — it creates both mapObject and
                // orbitRenderer if missing. Now that MapView.fetch is available, the
                // guard inside AddOrbitRenderer passes. The method is idempotent.
                Traverse.Create(v).Method("AddOrbitRenderer").GetValue();

                if (v.orbitRenderer == null && needsRenderer)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "EnsureGhostOrbitRenderers: AddOrbitRenderer via Traverse had no effect on '{0}' pid={1} — " +
                        "method may have been renamed in a KSP update",
                        v.vesselName, v.persistentId));
                }

                // Configure rendering (same as post-Load block)
                if (v.orbitRenderer != null)
                {
                    v.orbitRenderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                    v.orbitRenderer.drawIcons = GhostConicDrawIcons;
                    if (!v.orbitRenderer.enabled)
                        v.orbitRenderer.enabled = true;
                }

                fixedCount++;
                ParsekLog.Info(Tag, string.Format(ic,
                    "EnsureGhostOrbitRenderers: fixed ghost '{0}' pid={1} (mapObj was null={2}, renderer was null={3}, " +
                    "now mapObj={4} renderer={5})",
                    v.vesselName, v.persistentId, needsMapObj, needsRenderer,
                    v.mapObject != null, v.orbitRenderer != null));
            }

            if (fixedCount > 0)
                ParsekLog.Info(Tag, string.Format(ic,
                    "EnsureGhostOrbitRenderers: fixed {0} of {1} ghost vessel(s)", fixedCount, ghosts.Count));
            else if (ghosts.Count > 0)
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "EnsureGhostOrbitRenderers: all {0} ghost vessel(s) already have orbit renderers", ghosts.Count));

            return fixedCount;
        }

        /// <summary>
        /// PURE. Why <see cref="EnsureGhostOrbitRenderers"/> must not repair right now, or
        /// null when the repair may run. Quitting wins over a remove-all in progress because
        /// it is the broader condition (a remove-all can run inside the quit teardown).
        /// </summary>
        internal static string ResolveEnsureOrbitRenderersSkipReason(
            bool applicationQuitting,
            bool removeAllGhostVesselsInProgress)
        {
            if (applicationQuitting)
                return EnsureOrbitRenderersSkipApplicationQuitting;
            if (removeAllGhostVesselsInProgress)
                return EnsureOrbitRenderersSkipRemoveAllInProgress;
            return null;
        }

        // ---- Phase 8e S0 Instrument 1: coverage-closure accounting (PURELY ADDITIVE) ----

        /// <summary>
        /// Clears this frame's coverage-closure sets. Called by the polyline Driver at the TOP of every
        /// LateUpdate decide walk (the same lifecycle the ownership-publish sets clear on) so the sets
        /// reflect ONLY the recordings the walk drew this frame. Diagnostic-only; nothing in the live
        /// render path reads these.
        /// </summary>
        internal static void ClearFrameCoverageSets()
        {
            drawnRecordingIdsThisFrame.Clear();
            protoLessCoverageRecordingIdsThisFrame.Clear();
            paintedRecordingIdsThisFrame.Clear();
        }

        /// <summary>
        /// Records that the polyline Driver's decide walk enqueued SOME trajectory line for
        /// <paramref name="recordingId"/> this frame (current-element leg, forward run leg, or forward
        /// arc). Called from the Driver's decide walk, already gated there on
        /// <see cref="MapRenderTrace.IsEnabled"/>. Diagnostic-only; no render/draw effect. See
        /// <see cref="paintedRecordingIdsThisFrame"/> for why this is broader than the ownership set.
        /// </summary>
        internal static void NotePaintedRecordingLine(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return;
            paintedRecordingIdsThisFrame.Add(recordingId);
        }

        /// <summary>
        /// Did the trajectory polyline actually paint ANY line for this ghost's recording this frame?
        /// The map-render probe's <c>line-blink</c> coverage input: a proto-orbit-line dark window is a
        /// render defect only if the map had NOTHING for the ghost across it, and the ghost's trajectory
        /// stays on screen through the inter-leg gaps that <see cref="IsPolylineOwningGhostPhase"/>
        /// reports false for. Same pid -&gt; RecordingId bridge and the same same-frame ordering as
        /// ownership (the Driver publishes at <c>[DefaultExecutionOrder(-50)]</c>, before the probe's
        /// LateUpdate). Always false when tracing is off, since the Driver only populates the set then -
        /// which is harmless because the probe only runs when tracing is on.
        /// </summary>
        internal static bool IsPolylinePaintingGhostTrajectory(uint pid)
        {
            return vesselPidToRecordingId.TryGetValue(pid, out string recId)
                && recId != null
                && paintedRecordingIdsThisFrame.Contains(recId);
        }

        /// <summary>Test-only seam: set/clear PAINTED-set membership without a live Driver walk.</summary>
        internal static void SetPaintedRecordingLineForTesting(string recordingId, bool painted)
        {
            if (string.IsNullOrEmpty(recordingId))
                return;
            if (painted) paintedRecordingIdsThisFrame.Add(recordingId);
            else paintedRecordingIdsThisFrame.Remove(recordingId);
        }

        /// <summary>
        /// Records that the autonomous polyline walk decided to DRAW a non-orbital leg for
        /// <paramref name="recordingId"/> this frame (the will-draw == actual-draw signal). When
        /// <paramref name="ghostPid"/> is 0 the recording has NO ProtoVessel ghost (pid-0
        /// atmospheric/ascent), so it is ALSO added to the proto-less coverage set - the Director's
        /// genuine accounting of a recording its enumerated <see cref="ghostMapVesselPids"/> set cannot
        /// see. Called from the Driver's decide walk, already gated by the Driver on
        /// <see cref="MapRenderTrace.IsEnabled"/>. Diagnostic-only; no render/draw effect.
        /// </summary>
        internal static void NoteDrawnRecordingCoverage(string recordingId, uint ghostPid)
        {
            if (string.IsNullOrEmpty(recordingId))
                return;
            drawnRecordingIdsThisFrame.Add(recordingId);
            // pid 0 => no proto vessel => the Director's enumerated set (ghostMapVesselPids) misses it;
            // the non-proto polyline path is the ONLY thing rendering it, so account for it here. A
            // proto-BEARING recording is intentionally NOT added (it is accounted via the pid bridge),
            // which keeps the assertion non-vacuous.
            if (ghostPid == 0)
                protoLessCoverageRecordingIdsThisFrame.Add(recordingId);
        }

        /// <summary>
        /// PURE accounting predicate (S0 Instrument 1): is a DRAWN recording ACCOUNTED FOR by the
        /// Director's coverage? Expressed entirely in the RecordingId domain (the draw domain). A drawn
        /// recording is accounted when EITHER it maps to a proto-bearing ghost pid (the Director's
        /// enumerated <see cref="ghostMapVesselPids"/> set, bridged back to RecordingIds via
        /// <see cref="vesselPidToRecordingId"/>) OR it is in the proto-less coverage set (the non-proto
        /// path's accounting). A drawn recording in NEITHER is the deletion-blocker: the autonomous walk
        /// drew it but the Director's accounted set does not cover it, so deleting the legacy ownership
        /// would silently drop it. Unit-testable (no Unity / no live state - all three inputs are
        /// passed in), so it can FIRE for a genuinely-unaccounted recording and PASS for an accounted one.
        /// </summary>
        internal static bool IsDrawnRecordingAccounted(
            string drawnRecordingId,
            ICollection<string> protoBearingRecordingIds,
            ICollection<string> protoLessCoverageRecordingIds)
        {
            if (string.IsNullOrEmpty(drawnRecordingId))
                return true; // a null/empty id is not a real drawn recording; never flag it
            if (protoBearingRecordingIds != null && protoBearingRecordingIds.Contains(drawnRecordingId))
                return true;
            if (protoLessCoverageRecordingIds != null
                && protoLessCoverageRecordingIds.Contains(drawnRecordingId))
                return true;
            return false;
        }

        /// <summary>
        /// Runs the S0 coverage-closure assertion over this frame's drawn-recording set, invoking
        /// <paramref name="onUnaccounted"/> once per drawn recording that is NEITHER proto-bearing NOR in
        /// the proto-less coverage set. Builds the proto-bearing RecordingId set ONCE (from the live
        /// <see cref="vesselPidToRecordingId"/> values - the Director's enumerated pid set bridged to the
        /// RecordingId domain) so the per-recording check is O(1). The callback receives
        /// <c>(recordingId, protoBearingCount, protoLessCoverageCount, drawnCount)</c> for the anomaly
        /// line. Diagnostic-only; the caller gates on <see cref="MapRenderTrace.IsEnabled"/>. No-ops when
        /// nothing drew this frame.
        /// </summary>
        internal static void AssertDrawnRecordingsAccounted(
            System.Action<string, int, int, int> onUnaccounted)
        {
            if (drawnRecordingIdsThisFrame.Count == 0)
                return;

            // Bridge the proto-bearing pids back into the RecordingId DOMAIN (the draw domain). Comparing
            // a pid-0 recording against a pid SET would always report "absent" - the task's explicit
            // false-positive trap. The values of vesselPidToRecordingId ARE the proto-bearing RecordingIds.
            protoBearingRecordingIdScratch.Clear();
            foreach (var kv in vesselPidToRecordingId)
                if (!string.IsNullOrEmpty(kv.Value))
                    protoBearingRecordingIdScratch.Add(kv.Value);

            foreach (string recId in drawnRecordingIdsThisFrame)
            {
                if (IsDrawnRecordingAccounted(
                        recId, protoBearingRecordingIdScratch, protoLessCoverageRecordingIdsThisFrame))
                    continue;
                onUnaccounted?.Invoke(
                    recId,
                    protoBearingRecordingIdScratch.Count,
                    protoLessCoverageRecordingIdsThisFrame.Count,
                    drawnRecordingIdsThisFrame.Count);
            }
        }

        /// <summary>Test-only seam: stamp this frame's drawn / proto-less coverage sets so
        /// <see cref="AssertDrawnRecordingsAccounted"/> and the pid-bridge can be exercised end-to-end
        /// from xUnit (the real producer is the Unity-coupled Driver walk). Mirrors the live
        /// <see cref="NoteDrawnRecordingCoverage"/> semantics.</summary>
        internal static void SetFrameCoverageForTesting(string recordingId, bool drawn, bool protoLess)
        {
            if (string.IsNullOrEmpty(recordingId))
                return;
            if (drawn) drawnRecordingIdsThisFrame.Add(recordingId);
            else drawnRecordingIdsThisFrame.Remove(recordingId);
            if (protoLess) protoLessCoverageRecordingIdsThisFrame.Add(recordingId);
            else protoLessCoverageRecordingIdsThisFrame.Remove(recordingId);
        }

        /// <summary>Test-only seam: stamp the proto-bearing pid bridge (pid -> recordingId) so the
        /// assertion's RecordingId-domain bridge can be exercised from xUnit.</summary>
        internal static void SetProtoBearingPidForTesting(uint pid, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) vesselPidToRecordingId.Remove(pid);
            else vesselPidToRecordingId[pid] = recordingId;
        }

        /// <summary>Test-only: clear all coverage-closure state (the S0 frame sets + the scratch), so a
        /// test starts from a known-empty accounting.</summary>
        internal static void ResetCoverageSetsForTesting()
        {
            drawnRecordingIdsThisFrame.Clear();
            protoLessCoverageRecordingIdsThisFrame.Clear();
            protoBearingRecordingIdScratch.Clear();
            // DELIBERATELY NOT the PAINTED set. This helper has a LIVE in-game caller
            // (ExtendedRuntimeTests' AccountedSetCoversDrawnSet, which calls it at entry and again in
            // finally), and for the painted set the polarity is inverted relative to the others: empty
            // means "nothing painted", which is the RAISE direction of the line-blink guard, and
            // `line-blink` is a GATED harness token. Stranding it empty mid-frame could inject a
            // spurious PARSEK-FAIL into any in-game batch that happens to run with tracing on and a
            // ghost mid-dark-window. Unit tests that need it cleared call ClearFrameCoverageSets(),
            // the same per-frame clear the live Driver runs.
        }

        /// <summary>
        /// The live orbit shape (semi-major axis, eccentricity) of a recording's ghost map vessel
        /// <paramref name="pid"/>: the orbit its stock line is drawn from, which the arc Prefix
        /// reads from the same OrbitDriver (design-map-lines-by-section.md 3.5). Read only; O(1)
        /// and allocation-free. False, with NaN, when the recording holds no map vessel with that
        /// pid or the vessel has no orbit.
        /// </summary>
        internal static bool TryGetGhostMapOrbitShape(int recordingIndex, uint pid, out double sma, out double ecc)
        {
            sma = double.NaN;
            ecc = double.NaN;
            if (pid == 0u || !vesselsByRecordingIndex.TryGetValue(recordingIndex, out Vessel v)
                || v == null || v.persistentId != pid)
                return false;
            Orbit orbit = v.orbitDriver != null ? v.orbitDriver.orbit : null;
            if (orbit == null) return false;
            sma = orbit.semiMajorAxis;
            ecc = orbit.eccentricity;
            return true;
        }

        /// <summary>
        /// The orbit line Postfix's below-atmosphere hide (<c>GhostOrbitLinePatch.Postfix</c>): a
        /// map vessel whose orbit sits below its reference body's atmosphere top shows no stock
        /// line and no icon. One predicate for the Postfix and the forward pass's stay test, so
        /// the two never read the line differently.
        /// </summary>
        internal static bool IsOrbitLineBelowAtmosphere(CelestialBody body, Orbit orbit)
        {
            return body != null && orbit != null
                && IsBelowAtmosphereTop(body.atmosphere, body.atmosphereDepth, orbit.altitude);
        }

        /// <summary>PURE core of <see cref="IsOrbitLineBelowAtmosphere"/>: strictly below the top
        /// of an atmosphere the body has.</summary>
        internal static bool IsBelowAtmosphereTop(bool hasAtmosphere, double atmosphereDepth, double altitude)
            => hasAtmosphere && altitude < atmosphereDepth;

        /// <summary>
        /// <see cref="IsOrbitLineBelowAtmosphere"/> for the per-recording ghost map vessel
        /// <paramref name="pid"/>, read the way the line Postfix reads it (the vessel's orbit
        /// driver's reference body and its orbit). False when the pid is not such a vessel.
        /// </summary>
        internal static bool IsGhostMapOrbitBelowAtmosphere(uint pid)
        {
            int recordingIndex = FindRecordingIndexByVesselPid(pid);
            if (pid == 0u || recordingIndex < 0
                || !vesselsByRecordingIndex.TryGetValue(recordingIndex, out Vessel v)
                || v == null || v.persistentId != pid)
                return false;
            OrbitDriver driver = v.orbitDriver;
            if (driver == null) return false;
            return IsOrbitLineBelowAtmosphere(driver.referenceBody, driver.orbit);
        }

        /// <summary>
        /// Resolve the visible orbit time window for a ghost vessel at the current UT.
        /// Recording-index ghosts use dynamic same-body gap carry; other segment-based
        /// ghosts fall back to their stored bounds.
        /// </summary>
        internal static bool TryGetVisibleOrbitBoundsForGhostVessel(
            uint vesselPid, double currentUT, out double startUT, out double endUT)
        {
            startUT = 0;
            endUT = 0;

            // Resolved once up front so both single-segment short-circuit branches below can pass it to
            // ExpandStoredBoundsAcrossEquivalentSegments. O(1) dictionary lookup, no side effects.
            int recordingIndex = FindRecordingIndexByVesselPid(vesselPid);

            // Loop-shifted ghost: the stored bounds are already in the live frame and match the
            // shifted orbit epoch, so use them directly. Re-deriving from the raw recorded
            // OrbitSegments at the live UT (below) would return raw recorded UTs that desync from
            // the shifted orbit when the live clock falls inside the member's recorded window.
            // Empty set off the loop path, so this never fires for non-loop ghosts.
            if (ghostOrbitLoopShiftedPids.Contains(vesselPid)
                && TryGetStoredOrbitBoundsForGhostVessel(
                    vesselPid,
                    currentUT,
                    "loop-shifted",
                    out startUT,
                    out endUT))
            {
                // The stored bounds are a SINGLE applied OrbitSegment, so the arc clip would draw only
                // that fragment of a multi-fragment same-orbit coast (the loop SOI-approach hyperbola
                // splits into adjacent equivalent fragments). Expand the arc-clip window across those
                // element-equivalent fragments (read-only; ghostOrbitBounds is untouched) so the line
                // draws the whole approach in one frame instead of one piece then the rest seconds later.
                ExpandStoredBoundsAcrossEquivalentSegments(
                    vesselPid, recordingIndex, ref startUT, ref endUT, "loop-shifted");
                return true;
            }

            if (IsEndpointTailRecordingGhost(vesselPid, recordingIndex)
                && TryGetStoredOrbitBoundsForGhostVessel(
                    vesselPid,
                    currentUT,
                    "endpoint-tail",
                    out startUT,
                    out endUT))
            {
                // Same single-segment clip structure as the loop-shifted branch. An EndpointTail
                // synthetic segment's startUT may not exist verbatim in the recorded OrbitSegments;
                // when no seed matches the expansion is a no-op (keeps stored bounds, behaviour-identical
                // to today). Otherwise it widens across the equivalent recorded fragments.
                ExpandStoredBoundsAcrossEquivalentSegments(
                    vesselPid, recordingIndex, ref startUT, ref endUT, "endpoint-tail");
                return true;
            }

            var committed = PlaybackRows.All;
            if (recordingIndex >= 0
                && committed != null
                && recordingIndex < committed.Count
                && committed[recordingIndex].HasOrbitSegments
                && TrajectoryMath.TryGetOrbitWindowForMapDisplay(
                    committed[recordingIndex].OrbitSegments, currentUT,
                    out OrbitSegment segment,
                    out startUT,
                    out endUT,
                    out int firstVisibleIndex,
                    out int lastVisibleIndex,
                    out bool carriedAcrossGap))
            {
                ParsekLog.VerboseOnChange(Tag,
                    $"visible-window-segment|{vesselPid}",
                    $"segment|rec={recordingIndex}|segment={MillisecondsForStateKey(segment.startUT)}-{MillisecondsForStateKey(segment.endUT)}|gap={(carriedAcrossGap ? "gap" : "segment")}",
                    ic,
                    $"Map-visible orbit window pid={vesselPid} recIndex={recordingIndex} ut={currentUT:F2} body={segment.bodyName} " +
                    $"segmentUT={segment.startUT:F2}-{segment.endUT:F2} windowUT={startUT:F2}-{endUT:F2} " +
                    $"windowIndices={firstVisibleIndex}-{lastVisibleIndex} gapCarry={carriedAcrossGap}");

                if (PlaybackOrbitDiagnostics.TryBuildMapPredictedTailLog(
                    recordingIndex,
                    vesselPid,
                    committed[recordingIndex],
                    segment,
                    currentUT,
                    startUT,
                    endUT,
                    carriedAcrossGap,
                    out string mapRenderKey,
                    out string mapRenderMessage))
                {
                    ParsekLog.VerboseRateLimited("MapRender", mapRenderKey, mapRenderMessage, 1.0);
                }

                return true;
            }

            if (recordingIndex >= 0
                && committed != null
                && recordingIndex < committed.Count
                && committed[recordingIndex].HasOrbitSegments)
            {
                ParsekLog.VerboseOnChange(Tag,
                    string.Format(ic, "visible-window-none|{0}", vesselPid),
                    string.Format(ic, "none|rec={0}", recordingIndex),
                    string.Format(ic,
                        "Map-visible orbit window unavailable source=none reason=no-active-equivalent-segment " +
                        "pid={0} recIndex={1} ut={2:F2} — " +
                        "no active or equivalent same-orbit segment chain",
                        vesselPid, recordingIndex, currentUT));
            }

            if (TryGetStoredOrbitBoundsForGhostVessel(
                    vesselPid,
                    currentUT,
                    "fallback",
                    out startUT,
                    out endUT))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Resolve the body-frame time window for a ghost vessel at the current UT — the
        /// bounds covering all consecutive same-body OrbitSegments around the playback head.
        /// This is the wider window used by <see cref="Parsek.Patches.GhostOrbitLinePatch"/>
        /// to decide whether the rendered orbit line should stay on. Inside a body frame
        /// the line stays continuously visible across inter-segment burns / dropouts; only
        /// the SOI / body change at a frame boundary blanks it. Arc clipping and icon
        /// clamping still use <see cref="TryGetVisibleOrbitBoundsForGhostVessel"/> (segment
        /// bounds), so the line shape and icon position update per-segment as before.
        /// Reads the per-PID cache <see cref="ghostBodyFrameOrbitBounds"/>, which is populated
        /// by <see cref="UpdateGhostOrbitForRecording"/> at the same time the segment is applied
        /// (so the loop-epoch shift is baked in identically to <see cref="ghostOrbitBounds"/>).
        /// </summary>
        internal static bool TryGetBodyFrameOrbitBoundsForGhostVessel(
            uint vesselPid, double currentUT, out double startUT, out double endUT)
        {
            startUT = 0;
            endUT = 0;

            if (ghostBodyFrameOrbitBounds.TryGetValue(vesselPid, out var bf))
            {
                startUT = bf.startUT;
                endUT = bf.endUT;
                ParsekLog.VerboseOnChange(Tag,
                    $"body-frame-bounds|{vesselPid}",
                    $"body-frame|cached|{MillisecondsForStateKey(startUT)}-{MillisecondsForStateKey(endUT)}", ic,
                    $"Body-frame orbit bounds pid={vesselPid} source=cached ut={currentUT:F2} bodyFrameUT={startUT:F2}-{endUT:F2}");
                return true;
            }

            // Fallback to the stored per-segment bounds: a ghost that was created with
            // a segment but never had body-frame bounds cached (e.g., a chain-pid ghost
            // taking a different code path) still gets gated by its existing arc-clip
            // bounds rather than rendering perpetually.
            return TryGetStoredOrbitBoundsForGhostVessel(
                vesselPid,
                currentUT,
                "fallback-body-frame",
                out startUT,
                out endUT);
        }

        private static bool TryGetStoredOrbitBoundsForGhostVessel(
            uint vesselPid,
            double currentUT,
            string reason,
            out double startUT,
            out double endUT)
        {
            startUT = 0;
            endUT = 0;

            if (!ghostOrbitBounds.TryGetValue(vesselPid, out var bounds))
                return false;

            startUT = bounds.startUT;
            endUT = bounds.endUT;
            string source;
            if (string.Equals(reason, "endpoint-tail", StringComparison.Ordinal))
                source = "stored-bounds-endpoint-tail";
            else if (string.Equals(reason, "loop-shifted", StringComparison.Ordinal))
                source = "stored-bounds-loop-shifted";
            else if (string.Equals(reason, "loop-shifted-body-frame", StringComparison.Ordinal))
                source = "stored-bounds-loop-shifted-body-frame";
            else if (string.Equals(reason, "endpoint-tail-body-frame", StringComparison.Ordinal))
                source = "stored-bounds-endpoint-tail-body-frame";
            else if (string.Equals(reason, "fallback-body-frame", StringComparison.Ordinal))
                source = "stored-bounds-fallback-body-frame";
            else
                source = "stored-bounds-fallback";
            ParsekLog.VerboseOnChange(Tag,
                $"visible-window-stored-bounds|{vesselPid}|{reason}",
                $"stored-bounds|{reason}|{MillisecondsForStateKey(startUT)}-{MillisecondsForStateKey(endUT)}",
                ic,
                $"Map-visible orbit window pid={vesselPid} source={source} ut={currentUT:F2} windowUT={startUT:F2}-{endUT:F2}");
            return true;
        }

        /// <summary>
        /// A UT for an on-change state key, at the millisecond step of an "F3" text. A whole number
        /// is written into the key without a string; a formatted double is not. The three
        /// non-finite values stay apart from each other and from every real UT.
        /// </summary>
        internal static long MillisecondsForStateKey(double ut)
        {
            if (double.IsNaN(ut)) return long.MinValue + 1;
            if (double.IsPositiveInfinity(ut)) return long.MaxValue;
            if (double.IsNegativeInfinity(ut)) return long.MinValue;
            return (long)Math.Round(ut * 1000.0, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Expand a stored SINGLE-segment arc-clip window (loop-shifted / endpoint-tail branches) across
        /// element-equivalent adjacent recorded OrbitSegments so the orbit line draws one continuous
        /// same-orbit arc instead of a single fragment. Mirrors the non-loop merge
        /// (<see cref="TrajectoryMath.TryGetOrbitWindowForMapDisplay"/>) the loop path short-circuits past.
        ///
        /// <para>The stored bounds (<paramref name="startUT"/>/<paramref name="endUT"/>) are in the LIVE
        /// frame (the orbit epoch + bounds were shifted by <c>loopEpochShiftSeconds</c> when applied); the
        /// recorded OrbitSegments are RAW. To compare/merge in ONE consistent frame this un-shifts the
        /// stored bounds to raw via <see cref="MapLiveUTToEffUT"/>, expands on the RAW segments, then
        /// re-applies +shift to the merged result. Writes back to the ref params ONLY when more than one
        /// fragment coalesced; a no-seed-match or single-fragment result leaves them at the stored values
        /// (behaviour-identical to before). Reads <c>RecordingStore.CommittedRecordings</c> only (the same
        /// raw committed read the adjacent non-loop branch makes); NEVER mutates <c>ghostOrbitBounds</c>,
        /// so the icon-drive / SetOrbit epoch stay on the single applied segment and only the drawn arc
        /// sweep widens.</para>
        /// </summary>
        private static void ExpandStoredBoundsAcrossEquivalentSegments(
            uint vesselPid, int recordingIndex, ref double startUT, ref double endUT, string reason)
        {
            var committed = PlaybackRows.All;
            if (recordingIndex < 0
                || committed == null
                || recordingIndex >= committed.Count
                || committed[recordingIndex] == null
                || !committed[recordingIndex].HasOrbitSegments)
            {
                return;
            }

            double shift = GetGhostOrbitEpochShift(vesselPid);
            double rawStart = MapLiveUTToEffUT(startUT, shift);
            double rawEnd = MapLiveUTToEffUT(endUT, shift);

            if (!TrajectoryMath.TryExpandStoredSingleSegmentWindow(
                    committed[recordingIndex].OrbitSegments,
                    rawStart,
                    rawEnd,
                    out double rawExpandedStart,
                    out double rawExpandedEnd,
                    out int firstVisibleIndex,
                    out int lastVisibleIndex,
                    out int fragmentCount))
            {
                return;
            }

            if (fragmentCount <= 1)
                return;

            // The first arc of a folded re-aimed transfer starts with the recorded coast and ends in
            // the middle of it: widened over that coast it would be drawn on past the fold, along an
            // orbit the ship leaves there.
            if (rawEnd < rawExpandedEnd
                && Parsek.Reaim.ReaimPlaybackResolver.Shared.IsBuiltOrbitChange(
                    committed[recordingIndex].RecordingId, rawEnd))
                return;

            // The expansion is purely ADDITIVE: it widens one applied fragment across its element-
            // equivalent recorded neighbours so the same-orbit coast draws in one frame. It must NEVER
            // shrink the stored window. A re-aimed loop transfer stores the FULL synthesized
            // [departure, arrival] span, but the RAW recorded segments walked above were split mid-coast
            // (a recorded mid-course element change > the equivalence tolerance), so the walk stops at the
            // split and would otherwise truncate the drawn arc partway to the target. Union with the stored
            // window (startUT/endUT still hold the caller's stored bounds here) so the expansion can only
            // ever widen, never truncate.
            TrajectoryMath.UnionArcWindowWithStored(
                startUT, endUT,
                rawExpandedStart + shift, rawExpandedEnd + shift,
                out double widenedStartUT, out double widenedEndUT, out bool clampedToStored);
            startUT = widenedStartUT;
            endUT = widenedEndUT;

            // This resolves every render frame while a loop ghost approaches an SOI; emit only when the
            // coalesced window changes (VerboseOnChange) so the merge decision is captured without
            // per-frame spam, mirroring the stored-bounds VerboseOnChange site just above.
            ParsekLog.VerboseOnChange(Tag,
                string.Format(ic, "loop-arc-coalesce|{0}|{1}", vesselPid, reason),
                string.Format(ic, "coalesce|{0}|{1}-{2}|{3:F3}-{4:F3}|{5}",
                    fragmentCount, firstVisibleIndex, lastVisibleIndex, startUT, endUT, clampedToStored),
                string.Format(ic,
                    "Loop arc-window coalesced pid={0} recIndex={1} reason={2} fragments={3} " +
                    "segIndices={4}-{5} rawWindowUT={6:F2}-{7:F2} shiftedWindowUT={8:F2}-{9:F2} " +
                    "clampedToStored={10} loopShift={11:F2}",
                    vesselPid, recordingIndex, reason, fragmentCount,
                    firstVisibleIndex, lastVisibleIndex,
                    rawExpandedStart, rawExpandedEnd,
                    startUT, endUT, clampedToStored, shift));
        }

        /// <summary>
        /// The plan digest (<see cref="Parsek.Reaim.ReaimMemberKey"/>) behind the re-aimed window
        /// <see cref="ResolveEffectiveMapOrbitSegments(int, string, List{OrbitSegment}, double, GhostPlaybackLogic.LoopUnitSet, out long)"/>
        /// returned with <paramref name="windowIndex"/>: the member's own, or for a turned later piece
        /// the transfer member's, whose window it shares. 0 for a recorded list (window -1). A window
        /// number alone is not a cache key: a loop started again counts from 0 over another schedule.
        /// </summary>
        /// <remarks>The coast from a real station the list has at <paramref name="liveUT"/> is told with it.</remarks>
        internal static ulong ResolveReaimWindowDigest(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            GhostPlaybackLogic.LoopUnitSet loopUnits, long windowIndex, double liveUT = double.NaN,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            ulong flown = ResolveFlownWindowDigest(committedIndex, recordingId, recorded, loopUnits, windowIndex);
            LaunchPathChange leave = windowIndex < 0 ? null : GhostPlaybackLogic.PathChangeOf(loopUnits, committedIndex, liveUT, copyCycle);
            flown = leave == null ? flown : unchecked(flown * 1099511628211UL ^ leave.Digest) | 1UL;
            ulong wayOut = windowIndex >= 0 && loopUnits?.WaysOut != null && loopUnits.TryGetUnitForMember(committedIndex, out GhostPlaybackLogic.LoopUnit unit)
                ? GhostPlaybackLogic.WayOutDigest(loopUnits, unit, recorded, windowIndex) : 0UL;
            return wayOut == 0UL ? flown : unchecked(flown * 1099511628211UL ^ wayOut) | 1UL;
        }

        private static ulong ResolveFlownWindowDigest(
            int committedIndex, string recordingId, List<OrbitSegment> recorded,
            GhostPlaybackLogic.LoopUnitSet loopUnits, long windowIndex)
        {
            if (windowIndex < 0 || loopUnits == null
                || !loopUnits.TryGetUnitForMember(committedIndex, out GhostPlaybackLogic.LoopUnit unit))
                return 0UL;
            if (unit.DrawsEachLaunch)
                return OrbitListDigest(unit.PathOf(windowIndex)?.OrbitsOf(committedIndex, recorded));
            // Cycles count from 0 again on another schedule, so the launch itself is the key.
            if (GhostPlaybackLogic.TryGetAimedLaunch(
                    unit, double.NaN, windowIndex, out IAimedLaunch aim, out double offsetSeconds, out _))
                return (ulong)System.BitConverter.DoubleToInt64Bits(offsetSeconds) * 31UL
                    ^ (aim.TryGetAimedSegments(recordingId, recorded, offsetSeconds, out _, out List<OrbitSegment> coasts)
                        ? OrbitListDigest(coasts) : 0UL) | 1UL;
            Parsek.Reaim.ReaimMemberKey key = unit.ResolveReaimMemberKey(recordingId, recorded);
            return key.Eligible
                ? key.Digest
                : unit.ResolveReaimMemberKey(unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments).Digest;
        }
    }
}
