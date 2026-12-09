using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What the recorder does when a stock Alt+F12 teleport cheat (Set Orbit, Rendezvous,
    /// Set Position, and the middle-click pick that only fills Set Position's fields) moved
    /// the active vessel. Every one of those runs <c>FlightGlobals.PrepForOrbitSet</c>, sets
    /// the orbit, then <c>FlightGlobals.PostOrbitSet(oldBody)</c> (decompiled KSP 1.12.5);
    /// <see cref="Patches.CheatTeleportPatch"/> postfixes the latter.
    /// </summary>
    internal enum CheatTeleportAction
    {
        /// <summary>No live recorder: log only.</summary>
        NoLiveRecording = 0,
        /// <summary>The live recorder records another vessel: log only.</summary>
        OtherVessel,
        /// <summary>
        /// Cross-body while on rails with a coastable new orbit: stock fired
        /// <c>onVesselSOIChanged</c> inside <c>PostOrbitSet</c> BEFORE the postfix, and
        /// <see cref="FlightRecorder.OnVesselSOIChanged"/> already closed the old segment,
        /// re-captured the new orbit, split the section and set the SOI flag. Log only: the
        /// last recorded state (the go-on-rails sample or the old segment's end) and the new
        /// orbit share the teleport's UT, so the jump spans no time and there is no window a
        /// cut could land inside, and the new orbit keeps recording on rails (a warp right
        /// after the teleport stays recorded).
        /// </summary>
        CrossBodyHandledBySoi,
        /// <summary>On rails, same body, coastable new orbit: re-capture the orbit segment.</summary>
        OnRailsRecapture,
        /// <summary>
        /// On rails but the new orbit is not a coast (inside an atmosphere, or an airless
        /// sub-surface arc): leave rails bookkeeping, open an Absolute section, and let the
        /// go-off-rails sample finish the seam.
        /// </summary>
        OnRailsToAbsolute,
        /// <summary>Not on rails (surface / atmosphere start), same body: seam at go-off-rails.</summary>
        OffRailsSameBody,
        /// <summary>
        /// Not on rails, body changed: split the section by body now and arm the seam the
        /// go-off-rails writes on the new body.
        /// </summary>
        OffRailsCrossBody,
    }

    /// <summary>What moved the vessel: the stock cheat menu, or a Real Spawn Control
    /// placement jump (<see cref="TimeJumpManager.TickPendingPlacement"/>).</summary>
    internal enum TeleportCause
    {
        CheatMenu = 0,
        TimeJump,
    }

    internal static class CheatTeleportDecision
    {
        internal const string Tag = "Recorder";

        internal static CheatTeleportAction Decide(
            bool recorderLive,
            bool vesselIsRecorded,
            bool recorderOnRails,
            bool bodyChanged,
            bool newOrbitIsCoast)
        {
            if (!recorderLive)
                return CheatTeleportAction.NoLiveRecording;
            if (!vesselIsRecorded)
                return CheatTeleportAction.OtherVessel;
            if (recorderOnRails)
            {
                if (!newOrbitIsCoast)
                    return CheatTeleportAction.OnRailsToAbsolute;
                return bodyChanged
                    ? CheatTeleportAction.CrossBodyHandledBySoi
                    : CheatTeleportAction.OnRailsRecapture;
            }
            return bodyChanged
                ? CheatTeleportAction.OffRailsCrossBody
                : CheatTeleportAction.OffRailsSameBody;
        }

        /// <summary>
        /// True when the post-teleport orbit may be recorded as an orbit segment: the same
        /// layer-2 rule <see cref="FlightRecorder.OnVesselGoOnRails"/> applies (no segment
        /// inside an atmosphere), plus no segment for an airless sub-surface arc (periapsis at
        /// or below the surface), which is what Set Position onto an airless body produces.
        /// </summary>
        internal static bool IsPostTeleportOrbitACoast(
            bool bodyHasAtmosphere, double altitude, double atmosphereDepth, double periapsisAltitude)
        {
            if (double.IsNaN(altitude) || double.IsInfinity(altitude))
                return false;
            if (FlightRecorder.ShouldSkipOrbitSegmentForAtmosphere(bodyHasAtmosphere, altitude, atmosphereDepth))
                return false;
            if (!bodyHasAtmosphere && !(periapsisAltitude > 0.0))
                return false;
            return true;
        }

        /// <summary>
        /// Whether a teleport arms the seam section the next go-off-rails writes
        /// (<see cref="FlightRecorder.FinishPendingCheatTeleportAtOffRails"/>). A teleport is a
        /// discontinuity, not a phase change and not a transfer, on one body or across bodies:
        /// its boundary is a recorder bookkeeping artifact, so every teleport that leaves the
        /// vessel without a recorded state until the unpack (off rails, or on rails onto an
        /// orbit that is not a coast) is marked with a seam. The optimizer's step 1 never
        /// splits beside it (so a cross-body teleport is neither cut by the body rule nor kept
        /// as an SOI-change coast), and <see cref="RecordingDiscontinuities"/> reads the window
        /// from the last sample before it to the seam, so no cut lands inside the jump. The
        /// on-rails re-captures (<see cref="CheatTeleportAction.OnRailsRecapture"/>,
        /// <see cref="CheatTeleportAction.CrossBodyHandledBySoi"/>) record the new orbit from
        /// the teleport's own UT and arm nothing.
        /// </summary>
        internal static bool ArmsSeam(CheatTeleportAction action)
        {
            switch (action)
            {
                case CheatTeleportAction.OnRailsToAbsolute:
                case CheatTeleportAction.OffRailsSameBody:
                case CheatTeleportAction.OffRailsCrossBody:
                    return true;
                default:
                    return false;
            }
        }

        internal static string FormatLogLine(
            CheatTeleportAction action,
            string vesselName,
            uint vesselPid,
            string fromBody,
            string toBody,
            double ut,
            TeleportCause cause = TeleportCause.CheatMenu)
        {
            string head = cause == TeleportCause.TimeJump
                ? "Teleport detected (Real Spawn Control time jump): "
                : "Cheat teleport detected (Alt+F12 Set Orbit / Rendezvous / Set Position): ";
            return head
                + "vessel='" + (vesselName ?? "(null)") + "' pid="
                + vesselPid.ToString(CultureInfo.InvariantCulture)
                + " from=" + (fromBody ?? "(null)")
                + " to=" + (toBody ?? "(null)")
                + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture)
                + " action=" + action
                + " cause=" + CauseToken(cause);
        }

        internal static string CauseToken(TeleportCause cause)
        {
            return cause == TeleportCause.TimeJump ? "time-jump" : "cheat";
        }

        /// <summary>The prefix of the recorder's bookkeeping lines for one cause.</summary>
        internal static string BookkeepingPrefix(TeleportCause cause)
        {
            return cause == TeleportCause.TimeJump ? "Time jump" : "Cheat teleport";
        }
    }

    /// <summary>
    /// The marker a recorded teleport to another body leaves on the recording: a
    /// <see cref="SegmentEventType.CrossBodyTeleport"/> segment event at the teleport's UT.
    /// A teleport spans no flown time, so its body change has the same shape as an on-rails
    /// SOI crossing; only this marker tells them apart. Split rule version 4 reads it as a
    /// teleport fence (SplitRuleV4.TeleportFences), so the body change is never read
    /// as a transfer (docs/dev/design-split-rule-v4.md 3.1, todo
    /// CHEAT-TELEPORT-ONRAILS-CROSSBODY-SPLIT-V4). Same-body teleports write none. The writer in
    /// practice is another mod's direct <c>FlightGlobals.SetShipOrbit*</c> call: a Real Spawn
    /// Control placement never crosses bodies (<see cref="TimeJumpPlacement.EvaluateGates"/>
    /// refuses a body change, and the placement passes the reference body it already set on the
    /// orbit as the old body).
    /// </summary>
    internal static class CrossBodyTeleportMarker
    {
        /// <summary>True when a teleport the recorder handled moved the recorded vessel to
        /// another body: every recorded outcome with a body change (on rails onto a coast, on
        /// rails onto a non-coast, off rails), never a teleport of another vessel or with no
        /// live recording.</summary>
        internal static bool Writes(CheatTeleportAction action, bool bodyChanged)
        {
            if (!bodyChanged)
                return false;
            switch (action)
            {
                case CheatTeleportAction.CrossBodyHandledBySoi:
                case CheatTeleportAction.OnRailsToAbsolute:
                case CheatTeleportAction.OffRailsCrossBody:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The marker's details. The <c>time-jump</c> cause is defensive: no placement
        /// reaches a body change today (see the class comment), but a cause the recorder was
        /// handed is never written as another.</summary>
        internal static string FormatDetails(string fromBody, string toBody, TeleportCause cause)
        {
            return "from=" + (fromBody ?? string.Empty)
                + ";to=" + (toBody ?? string.Empty)
                + ";cause=" + (cause == TeleportCause.TimeJump ? "time-jump" : "cheat");
        }

        internal static SegmentEvent Create(double ut, string fromBody, string toBody, TeleportCause cause)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = SegmentEventType.CrossBodyTeleport,
                details = FormatDetails(fromBody, toBody, cause),
            };
        }
    }

    public partial class FlightRecorder
    {
        // A same-body teleport armed at PostOrbitSet and finished at the next go-off-rails,
        // when the vessel's live position is valid again (inside the postfix
        // v.latitude / v.altitude are still the pre-teleport values).
        private bool cheatTeleportSeamPending;
        private double cheatTeleportPendingUT = double.NaN;
        private bool cheatTeleportReseedPending;
        // Start UT of an orbit segment a time-jump placement re-captured; NaN otherwise.
        // Read once at the go-off-rails that closes it, for the boundary-gap line.
        private double timeJumpRecaptureStartUT = double.NaN;

        internal double TimeJumpRecaptureStartUTForTesting => timeJumpRecaptureStartUT;

        internal bool CheatTeleportSeamPendingForTesting => cheatTeleportSeamPending;

        internal void SetOnRailsStateForTesting(bool onRails, OrbitSegment segment)
        {
            isOnRails = onRails;
            currentOrbitSegment = segment;
        }

        internal bool IsOnRailsForTesting => isOnRails;

        /// <summary>
        /// Live entry point from <see cref="Patches.CheatTeleportPatch"/> (via
        /// <see cref="ParsekFlight.HandleCheatTeleport"/>). <paramref name="v"/> is the
        /// active vessel stock just moved; <paramref name="oldBody"/> is PostOrbitSet's
        /// argument.
        /// </summary>
        internal CheatTeleportAction OnCheatTeleport(
            Vessel v, CelestialBody oldBody,
            TeleportCause cause = TeleportCause.CheatMenu,
            Quaternion? orbitalFrameRotationOverride = null)
        {
            if (v == null)
                return CheatTeleportAction.NoLiveRecording;
            double ut = Planetarium.GetUniversalTime();
            CelestialBody newBody = v.mainBody;
            bool bodyChanged = oldBody != null && newBody != null && !ReferenceEquals(oldBody, newBody);

            bool coast = false;
            if (isOnRails && newBody != null && v.orbit != null)
            {
                coast = CheatTeleportDecision.IsPostTeleportOrbitACoast(
                    newBody.atmosphere, v.orbit.altitude, newBody.atmosphereDepth, v.orbit.PeA);
            }

            CheatTeleportAction action = CheatTeleportDecision.Decide(
                recorderLive: IsRecording,
                vesselIsRecorded: v.persistentId == RecordingVesselId,
                recorderOnRails: isOnRails,
                bodyChanged: bodyChanged,
                newOrbitIsCoast: coast);

            ParsekLog.Info(CheatTeleportDecision.Tag, CheatTeleportDecision.FormatLogLine(
                action, v.vesselName, v.persistentId, oldBody?.name, newBody?.name, ut, cause));

            WriteCrossBodyTeleportMarkerIfAny(action, bodyChanged, ut, oldBody?.name, newBody?.name, cause);

            if (action == CheatTeleportAction.NoLiveRecording
                || action == CheatTeleportAction.OtherVessel
                || action == CheatTeleportAction.CrossBodyHandledBySoi)
                return action;

            if (isRelativeMode)
                ClearRelativeModeForRailsTransition();

            OrbitSegment? recaptured = null;
            if (action == CheatTeleportAction.OnRailsRecapture)
            {
                OrbitSegment seg = CreateOrbitSegmentWithRotation(v, ut);
                // Right after a placement the vessel's cached CoM and velocity fields are
                // still the pre-move ones; the caller encodes against the placed state.
                if (orbitalFrameRotationOverride.HasValue)
                    seg.orbitalFrameRotation = orbitalFrameRotationOverride.Value;
                recaptured = seg;
            }

            SegmentEnvironment env = environmentHysteresis != null
                ? environmentHysteresis.CurrentEnvironment
                : SegmentEnvironment.ExoBallistic;
            ApplyCheatTeleportBookkeeping(action, ut, env, oldBody?.name, newBody?.name, recaptured, cause);
            RefreshFinalizationCache(v, cause == TeleportCause.TimeJump ? "time_jump_placement" : "cheat_teleport",
                force: true);
            return action;
        }

        /// <summary>
        /// Vessel-free half of <see cref="OnCheatTeleport"/> for the cross-body marker
        /// (<see cref="CrossBodyTeleportMarker"/>): writes it when the outcome moved the
        /// recorded vessel to another body, straight onto the active tree recording when it
        /// exists (the mid-flight serialization flush does not move
        /// <see cref="SegmentEvents"/>, so a marker left in the buffer would miss an F5),
        /// else into the recorder's buffer. Returns true when a marker was written.
        /// </summary>
        internal bool WriteCrossBodyTeleportMarkerIfAny(
            CheatTeleportAction action,
            bool bodyChanged,
            double ut,
            string fromBody,
            string toBody,
            TeleportCause cause)
        {
            if (!CrossBodyTeleportMarker.Writes(action, bodyChanged))
                return false;
            SegmentEvent marker = CrossBodyTeleportMarker.Create(ut, fromBody, toBody, cause);
            string target;
            string activeRecId = ActiveTree?.ActiveRecordingId;
            if (activeRecId != null
                && ActiveTree.Recordings != null
                && ActiveTree.Recordings.TryGetValue(activeRecId, out Recording treeRec)
                && treeRec != null)
            {
                if (treeRec.SegmentEvents == null) treeRec.SegmentEvents = new List<SegmentEvent>();
                treeRec.SegmentEvents.Add(marker);
                List<SegmentEvent> sorted = StableSortByUT(treeRec.SegmentEvents, e => e.ut);
                treeRec.SegmentEvents.Clear();
                treeRec.SegmentEvents.AddRange(sorted);
                treeRec.MarkFilesDirty();
                target = "tree recording " + activeRecId;
            }
            else
            {
                SegmentEvents.Add(marker);
                target = "recorder buffer";
            }
            ParsekLog.Info("Recorder",
                $"{CheatTeleportDecision.BookkeepingPrefix(cause)}: cross-body teleport marker written " +
                $"{fromBody ?? "(null)"} -> {toBody ?? "(null)"} at UT={ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                $"action={action} on {target} (split rule 4 reads it as a fence, not a transfer)");
            return true;
        }

        /// <summary>
        /// Vessel-free half of <see cref="OnCheatTeleport"/>: orbit-segment and track-section
        /// bookkeeping for one teleport, so xUnit can drive it.
        /// </summary>
        internal void ApplyCheatTeleportBookkeeping(
            CheatTeleportAction action,
            double ut,
            SegmentEnvironment env,
            string fromBody,
            string toBody,
            OrbitSegment? recapturedSegment,
            TeleportCause cause = TeleportCause.CheatMenu)
        {
            string utText = ut.ToString("F2", CultureInfo.InvariantCulture);
            string prefix = CheatTeleportDecision.BookkeepingPrefix(cause);
            switch (action)
            {
                case CheatTeleportAction.OnRailsRecapture:
                {
                    CloseCurrentOrbitSegmentForCheatTeleport(ut);
                    if (recapturedSegment.HasValue)
                        currentOrbitSegment = recapturedSegment.Value;
                    CloseCurrentTrackSection(ut);
                    StartNewTrackSection(env, ReferenceFrame.OrbitalCheckpoint, ut,
                        TrackSectionSource.Checkpoint);
                    timeJumpRecaptureStartUT = cause == TeleportCause.TimeJump && recapturedSegment.HasValue
                        ? ut
                        : double.NaN;
                    ParsekLog.Info("Recorder",
                        $"{prefix}: orbit segment re-captured on rails (body={toBody ?? "(null)"}) at UT={utText}");
                    return;
                }
                case CheatTeleportAction.OnRailsToAbsolute:
                {
                    CloseCurrentOrbitSegmentForCheatTeleport(ut);
                    isOnRails = false;
                    CloseCurrentTrackSection(ut);
                    StartNewTrackSection(env, ReferenceFrame.Absolute, ut);
                    bool bodyChanged = !string.Equals(fromBody, toBody, StringComparison.Ordinal);
                    bool seam = CheatTeleportDecision.ArmsSeam(action);
                    ArmCheatTeleportPending(ut, seam);
                    ParsekLog.Info("Recorder",
                        $"{prefix}: new orbit is not a coast (body={toBody ?? "(null)"}) - left rails " +
                        $"bookkeeping, Absolute section at UT={utText}, seam={(seam ? 1 : 0)} " +
                        $"crossBody={(bodyChanged ? 1 : 0)} pending go-off-rails");
                    return;
                }
                case CheatTeleportAction.OffRailsSameBody:
                {
                    ArmCheatTeleportPending(ut, CheatTeleportDecision.ArmsSeam(action));
                    ParsekLog.Info("Recorder",
                        $"{prefix}: seam section pending go-off-rails (body={toBody ?? "(null)"}) at UT={utText}");
                    return;
                }
                case CheatTeleportAction.OffRailsCrossBody:
                {
                    CloseCurrentTrackSection(ut);
                    StartNewTrackSection(env, ReferenceFrame.Absolute, ut);
                    SoiChangePending = true;
                    SoiChangeFromBody = fromBody;
                    bool seam = CheatTeleportDecision.ArmsSeam(action);
                    ArmCheatTeleportPending(ut, seam);
                    ParsekLog.Info("Recorder",
                        $"{prefix}: section split by body {fromBody ?? "(null)"} -> {toBody ?? "(null)"} " +
                        $"at UT={utText} (SOI change flagged), seam={(seam ? 1 : 0)} pending go-off-rails");
                    return;
                }
                default:
                    return;
            }
        }

        /// <summary>
        /// Pure: the line written when the go-off-rails closes a segment a time-jump placement
        /// re-captured (plan 1.5 recording facet): its length, and how far the live vessel
        /// stands from that segment's own prediction at the unpack UT.
        /// </summary>
        internal static string FormatTimeJumpRecaptureCloseLine(
            double startUT, double endUT, double boundaryGapMeters)
        {
            return "Time jump: re-captured orbit segment closed at go-off-rails UT="
                + endUT.ToString("F2", CultureInfo.InvariantCulture)
                + " start=" + startUT.ToString("F2", CultureInfo.InvariantCulture)
                + " length=" + (endUT - startUT).ToString("F2", CultureInfo.InvariantCulture) + "s"
                + " boundaryGapToSegment=" + TimeJumpPlacement.FormatMeters(boundaryGapMeters) + "m";
        }

        /// <summary>
        /// True when <paramref name="closedSegment"/> is the one a time-jump placement
        /// re-captured; clears the marker either way.
        /// </summary>
        internal bool ConsumeTimeJumpRecapture(OrbitSegment closedSegment)
        {
            double start = timeJumpRecaptureStartUT;
            timeJumpRecaptureStartUT = double.NaN;
            return !double.IsNaN(start) && Math.Abs(closedSegment.startUT - start) <= 1e-6;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double MeasureSegmentBoundaryGap(Vessel v, OrbitSegment segment, double ut)
        {
            if (v == null || v.mainBody == null)
                return double.NaN;
            Orbit orbit = MapRenderProbe.BuildOrbitFromSegment(segment, v.mainBody);
            if (orbit == null)
                return double.NaN;
            Vector3d predicted = v.mainBody.position
                + TrajectoryMath.SwizzleZupBodyRelativeToWorld(orbit.getRelativePositionAtUT(ut));
            return (v.GetWorldPos3D() - predicted).magnitude;
        }

        private void LogTimeJumpRecaptureCloseIfAny(Vessel v, OrbitSegment closedSegment)
        {
            if (!ConsumeTimeJumpRecapture(closedSegment))
                return;
            double gap = double.NaN;
            try
            {
                gap = MeasureSegmentBoundaryGap(v, closedSegment, closedSegment.endUT);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("Recorder", "Time jump: boundary gap not measured: " + ex.Message);
            }
            ParsekLog.Info("Recorder",
                FormatTimeJumpRecaptureCloseLine(closedSegment.startUT, closedSegment.endUT, gap));
        }

        private void ArmCheatTeleportPending(double ut, bool seam)
        {
            cheatTeleportSeamPending = seam;
            cheatTeleportReseedPending = true;
            cheatTeleportPendingUT = ut;
        }

        private void CloseCurrentOrbitSegmentForCheatTeleport(double ut)
        {
            if (!isOnRails)
                return;
            currentOrbitSegment.endUT = ut;
            // A segment opened in this same frame (PrepForOrbitSet's GoOnRails) carries the
            // pre-teleport elements over zero time; nothing can play it, so drop it.
            if (currentOrbitSegment.endUT > currentOrbitSegment.startUT)
            {
                OrbitSegments.Add(currentOrbitSegment);
                AddOrbitSegmentToCurrentTrackSection(currentOrbitSegment);
            }
            else
            {
                ParsekLog.Verbose("Recorder",
                    "Cheat teleport: dropped zero-length pre-teleport orbit segment at UT=" +
                    ut.ToString("F2", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Finishes an armed teleport at the go-off-rails that follows it (stock holds the
        /// unpack for 10 frames). For a seam-armed teleport (<see cref="CheatTeleportDecision.ArmsSeam"/>,
        /// on one body or across bodies) it writes a zero-duration seam section holding the
        /// first post-teleport frame (the producer-C shape of
        /// <c>BackgroundRecorder.FlushLoadedStateForOnRailsTransition</c>) and opens the next
        /// section, so neither boundary is a split candidate; across bodies the section the
        /// teleport opened on the new body is still empty here and the close discards it (the
        /// unpack hold is well under a second), so the seam is the first section on the new body. Returns true when a pending
        /// teleport was consumed. <paramref name="commitBoundaryFrame"/> commits the live
        /// sample into the current section (the live caller passes SamplePosition).
        /// </summary>
        internal bool FinishPendingCheatTeleportAtOffRails(
            double ut, SegmentEnvironment env, Action commitBoundaryFrame)
        {
            if (!cheatTeleportReseedPending && !cheatTeleportSeamPending)
                return false;

            bool seam = cheatTeleportSeamPending;
            double armedUT = cheatTeleportPendingUT;
            cheatTeleportSeamPending = false;
            cheatTeleportReseedPending = false;
            cheatTeleportPendingUT = double.NaN;

            if (!seam)
            {
                commitBoundaryFrame?.Invoke();
                ParsekLog.Verbose("Recorder",
                    "Cheat teleport: go-off-rails after a teleport armed without a seam at UT=" +
                    armedUT.ToString("F2", CultureInfo.InvariantCulture));
                return true;
            }

            CloseCurrentTrackSection(ut);
            StartNewTrackSection(env, ReferenceFrame.Absolute, ut);
            currentTrackSection.isBoundarySeam = true;
            commitBoundaryFrame?.Invoke();
            int seamFrames = currentTrackSection.frames?.Count ?? 0;
            if (seamFrames == 0)
            {
                // A payload-free seam would persist (seams always do) and make the codec read
                // the whole recording's section payload as incomplete; without a frame the
                // boundary is not worth marking.
                currentTrackSection.isBoundarySeam = false;
            }
            bool persistedSeam = currentTrackSection.isBoundarySeam;
            CloseCurrentTrackSection(ut);
            StartNewTrackSection(env, ReferenceFrame.Absolute, ut);
            ParsekLog.Info("Recorder",
                $"Cheat teleport: seam section written at go-off-rails UT={ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                $"(armed UT={armedUT.ToString("F2", CultureInfo.InvariantCulture)}, frames={seamFrames}, " +
                $"seam={(persistedSeam ? 1 : 0)})");
            return true;
        }
    }
}
