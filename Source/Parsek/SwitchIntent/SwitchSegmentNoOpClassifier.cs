using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// How a no-op switch-segment discard would resolve, used by the scene-exit
    /// hook to pick a teardown path. Computed live-side from the segment tree /
    /// restore-attempt state; the pure classifier does not produce it.
    /// </summary>
    internal enum SwitchSegmentDisposition
    {
        /// <summary>Not classified / not applicable.</summary>
        None = 0,

        /// <summary>The segment subtree IS the whole live active tree (a fresh
        /// standalone tree from a Fly / Switch-To to a vessel unrelated to any
        /// Parsek tree). Safe to drop the whole active tree — identical to the
        /// idle-on-pad whole-tree teardown.</summary>
        Standalone = 1,

        /// <summary>The segment was appended to a restored clone of an
        /// already-committed tree. The committed original is untouched in the
        /// committed store; the clone wrapper can be dropped. Scene-exit handling
        /// is DEFERRED (covered by the in-flight re-switch hook).</summary>
        CommittedRestoreClone = 2,

        /// <summary>The segment continues a BG-tracked member of a still-live
        /// active tree that has other content beyond the segment. Scene-exit
        /// handling is DEFERRED (the rest of the tree must still commit).</summary>
        BgMemberOrMixed = 3,
    }

    /// <summary>
    /// Pure predicate: did a resumed (Tracking-Station Fly / KSC marker Fly / map
    /// Switch-To) recording segment change anything meaningful, or is it a no-op
    /// that can be auto-discarded so we do not prolong the ghost state for a
    /// segment that did nothing?
    ///
    /// <para>"Meaningful" (segment KEPT) means any of: a structural / geometry /
    /// dock / undock / deploy / parachute / robotic / inventory part event, or an
    /// engine / RCS event at positive throttle (see <see cref="IsMeaningfulPartEvent"/>);
    /// any segment event other than the recording-discontinuity
    /// <see cref="SegmentEventType.TimeJump"/> marker (controller change, part
    /// add/remove/destroy, crew loss — see the gate's note: this is a defensive
    /// surface, segment events are not flushed at the live decision point and
    /// nothing meaningful is missed because those events ride flushed part
    /// events); a flag plant; a dock target; a science-lab payout during the
    /// segment (see <see cref="LabPaidScience"/>); science data that came aboard or
    /// left (see <see cref="ScienceDataMoved"/>); any non-boring track section
    /// (atmospheric flight, exo-propulsive thrust, surface motion / rover driving,
    /// or airless-body approach — see <see cref="GhostPlaybackLogic.IsBoringEnvironment"/>);
    /// or a change in orbit elements between the segment's first and last orbital
    /// samples.</para>
    ///
    /// <para>Conservative bias: when in doubt, KEEP (return non-null
    /// <c>keepReason</c>). The decision reuses already-recorded data only — there
    /// is no event for an intra-vessel fuel transfer and the vessel resource
    /// totals do not change on one, so a coasting segment whose only activity was
    /// a tank-to-tank transfer is NOT detectable here and would be discarded; see
    /// the plan's Known Limitation.</para>
    ///
    /// <para>EC drain, light / thermal-animation toggles, and pure time-warp
    /// coasting are deliberately NOT meaningful. Neither is motion the physics
    /// makes on its own (owner ruling 2026-11-01: the player has to actually move
    /// the vehicle): wheel suspension / steering / motor robotic events, robotic
    /// "off" transitions, EVA ragdoll events, and a SurfaceMobile
    /// section in which the vessel never got
    /// <see cref="SurfaceMotionMinDisplacementMeters"/> from where it started.</para>
    /// </summary>
    internal static class SwitchSegmentNoOpClassifier
    {
        /// <summary>Fractional tolerance on semi-major-axis change (0.1%).</summary>
        internal const double OrbitSemiMajorAxisToleranceFraction = 1e-3;

        /// <summary>Absolute tolerance on eccentricity change.</summary>
        internal const double OrbitEccentricityToleranceAbs = 1e-3;

        /// <summary>Tolerance on the turn of the orbit's plane and of its periapsis (degrees).</summary>
        internal const double OrbitAngleToleranceDeg = 0.1;

        private struct OrbitSample
        {
            public double inc, ecc, sma, lan, aop;
            public string body;
        }

        /// <summary>
        /// A visit in which a lab paid science is kept, like a flight on the pad (owner ruling
        /// 2026-10-17): the payout is banked the moment it is transmitted, and a rewind gives the
        /// lab its data back. Dropped, the visit would leave the payout in the ledger with no
        /// flight that owns it, so nothing would hold the lab's ship until the visit's date and
        /// the same data would pay again. Reads the live event store, where the payout is tagged
        /// to the recording of the visit. Logs the keep.
        /// </summary>
        private static bool LabPaidScience(
            Recording segment, double sinceUT, string caller, IReadOnlyList<GameStateEvent> events,
            out string keepReason)
        {
            keepReason = null;
            if (string.IsNullOrEmpty(segment.RecordingId))
                return false;
            int payouts = GameStateStore.CountLabPayouts(
                events, new[] { segment.RecordingId }, sinceUT);
            if (payouts == 0)
                return false;
            keepReason = "lab-payout";
            ParsekLog.Info("SwitchSegment",
                string.Format(CultureInfo.InvariantCulture,
                    "{0}: kept rec={1} vessel=\"{2}\" - {3} lab payout(s) since={4:R}",
                    caller, segment.RecordingId, segment.VesselName ?? "(null)", payouts, sinceUT));
            return true;
        }

        /// <summary>
        /// Science data came to the ship or left it: taken or stored by a kerbal, sent, processed in
        /// a lab, thrown away, or put straight into a container by a mod. Only this visit says so;
        /// dropped, the next rewind puts the ship back from its older snapshot, where a taken result
        /// is still aboard and a gathered one is missing (design 12.6, "Running/collecting science
        /// experiments"). A stock run of an experiment writes no such move: its
        /// <see cref="PartEventType.ScienceExperimentRun"/> keeps the visit. Data that only changed
        /// part on one ship is written nowhere and changes nothing, like pumped fuel.
        /// <para>A move AT <paramref name="sinceUT"/> is the saved flight's: a shortened ending puts
        /// its later moves on the new end (<see cref="ScienceDataMoveList.ClampPastUT"/>), and the
        /// tracker sees a change only after the visit began. Logs the keep.</para>
        /// </summary>
        private static bool ScienceDataMoved(
            Recording segment, double sinceUT, string caller, out string keepReason)
        {
            keepReason = null;
            List<ScienceDataMove> moves = segment.ScienceDataMoves;
            if (moves == null)
                return false;
            int count = 0;
            ScienceDataMove first = null;
            for (int i = 0; i < moves.Count; i++)
            {
                ScienceDataMove m = moves[i];
                if (m == null || m.IsRaw || (!double.IsNaN(sinceUT) && !(m.UT > sinceUT)))
                    continue;
                if (first == null) first = m;
                count++;
            }
            if (first == null)
                return false;
            keepReason = "science-data:" + first.Cause;
            ParsekLog.Info("SwitchSegment",
                string.Format(CultureInfo.InvariantCulture,
                    "{0}: kept rec={1} vessel=\"{2}\" - {3} science data move(s) since={4:R}, first side={5} " +
                    "cause={6} subject='{7}' ut={8:F2}",
                    caller, segment.RecordingId, segment.VesselName ?? "(null)", count, sinceUT,
                    first.Side, first.Cause, first.SubjectId, first.UT));
            return true;
        }

        /// <summary>
        /// Returns true when <paramref name="segment"/> is a no-op (safe to
        /// auto-discard). On a false return, <paramref name="keepReason"/> names
        /// the first gate that decided to keep the segment (for logging).
        /// </summary>
        /// <param name="segment">The resumed segment recording (already flushed
        /// from the live recorder by the caller).</param>
        /// <param name="segmentHasDescendants">True when the segment spawned
        /// descendant recordings (dock / undock / EVA / decouple / breakup
        /// children) — computed live-side from the tree topology.</param>
        internal static bool IsNoOpSegment(
            Recording segment, bool segmentHasDescendants, out string keepReason)
        {
            keepReason = null;

            if (segment == null)
            {
                keepReason = "segment-null";
                return false;
            }

            // A sealed destruction terminal means the vessel was destroyed during
            // the segment — a world-state change worth keeping. (Also caught by the
            // Destroyed part event below, but the sealed flag is the cheapest gate.)
            // Check BOTH the bool and the terminal: some destruction paths set only
            // TerminalStateValue=Destroyed (ApplyDestroyedFallback) and some set
            // only the bool; either is an unambiguous destruction.
            if (segment.VesselDestroyed)
            {
                keepReason = "vessel-destroyed";
                return false;
            }
            if (segment.TerminalStateValue == TerminalState.Destroyed)
            {
                keepReason = "terminal-destroyed";
                return false;
            }

            // Descendants (debris / EVA / dock children) → something happened.
            if (segmentHasDescendants)
            {
                keepReason = "has-descendants";
                return false;
            }

            // Meaningful part events (see IsMeaningfulPartEvent): structural /
            // geometry events always count; engine / RCS events count only when
            // actively firing (positive throttle). Cosmetic light / thermal
            // events, "off" transitions (shutdown / stop / zero throttle,
            // including the zero-throttle resume seeds the recorder emits) and
            // physics-made motion (wheel robotic events, ragdoll) do NOT count;
            // a real burn is independently caught by the ExoPropulsive track
            // section + the positive-throttle event, a real drive by the
            // surface-motion gate below.
            var passive = new PassiveSignalTally();
            if (segment.PartEvents != null)
            {
                for (int i = 0; i < segment.PartEvents.Count; i++)
                {
                    PartEvent evt = segment.PartEvents[i];
                    if (IsMeaningfulPartEvent(evt, segment, ref passive))
                    {
                        keepReason = "part-event:" + evt.eventType;
                        return false;
                    }
                }
            }

            // Any segment event except the TimeJump discontinuity marker counts:
            // CrewLost, Controller*, Part{Added,Removed,Destroyed}, CrewTransfer.
            // (Do NOT reuse IsGhostingSegmentEvent here — it returns false for
            // CrewTransfer and the crew/controller types, which this gate keeps.)
            //
            // NOTE: mostly redundant. The scene-exit and re-switch flush
            // (FlushRecorderIntoActiveTreeForSerialization) moves the recorder's
            // segment events here, and a breakage or part destruction also has a
            // Decoupled / Destroyed PartEvent (caught above). A kerbal who only
            // moved inside the ship writes no event, by the owner's ruling (2026-12-24): like
            // pumped fuel it keeps no visit. Recording.CrewSeatings notes it for the cabin
            // view, and this check must not read that list.
            if (segment.SegmentEvents != null)
            {
                for (int i = 0; i < segment.SegmentEvents.Count; i++)
                {
                    SegmentEventType t = segment.SegmentEvents[i].type;
                    // A held part is a preview; what the kerbal did with it (placed, attached,
                    // dropped) is recorded on its own, so holding one changes nothing by itself.
                    // A cable that already hung there is written down again when the visit starts.
                    if (t != SegmentEventType.TimeJump && !HeldPartTrack.IsHeldPartEvent(t)
                        && !CableTrack.IsRestatement(segment.SegmentEvents[i]))
                    {
                        keepReason = "segment-event:" + t;
                        return false;
                    }
                }
            }

            // A flag was planted.
            if (segment.FlagEvents != null && segment.FlagEvents.Count > 0)
            {
                keepReason = "flag-event";
                return false;
            }

            // A crew mod took a kerbal out of the ship: he is free from then on, and only this
            // visit says so. Dropped, the saved flight would keep him aboard for good.
            if (segment.CrewTakenOutAlive != null && segment.CrewTakenOutAlive.Count > 0)
            {
                keepReason = "crew-taken-out";
                return false;
            }

            // A lab paid science while the segment was being recorded.
            if (LabPaidScience(segment, double.NaN, "IsNoOpSegment", GameStateStore.Events, out keepReason))
                return false;

            // Science data came aboard or left.
            if (ScienceDataMoved(segment, double.NaN, "IsNoOpSegment", out keepReason))
                return false;

            // A drive order given, changed or cancelled (BonVoyage): the ship goes elsewhere because of this visit.
            if (BonVoyageBridge.OrderChangedSince(segment, segment.StartUT))
            {
                keepReason = "drive-order";
                return false;
            }

            // A docking happened (redundant with the Docked part event + dock
            // child branch point, kept as a cheap defense).
            if (segment.DockTargetVesselPid != 0)
            {
                keepReason = "dock-target";
                return false;
            }

            // Data-loss safeguard (mirrors IsActiveTreeIdleOnPad's Bug #290d
            // "0 points = data-loss, not idle" guard): if the segment carries no
            // trajectory payload at all — no usable points, no sections, no orbit
            // segments — we cannot confirm it is genuinely empty (a sidecar that
            // failed to load looks the same as a switch that recorded nothing), so
            // KEEP rather than risk discarding a recording whose data simply did
            // not load. A genuine no-op coast / sit always has >= 2 points and a
            // boring section, so this only spares the near-empty sub-second case
            // (whose ghost cost is negligible anyway).
            int pointCount = segment.Points?.Count ?? 0;
            int sectionCount = segment.TrackSections?.Count ?? 0;
            int orbitSegmentCount = segment.OrbitSegments?.Count ?? 0;
            if (pointCount < 2 && sectionCount == 0 && orbitSegmentCount == 0)
            {
                keepReason = "insufficient-data";
                return false;
            }

            // Every track section must be "boring": ExoBallistic (coasting in
            // space), SurfaceStationary (sitting still), or a SurfaceMobile
            // section whose frames show no real displacement (settling). Any
            // Atmospheric, ExoPropulsive (thrust), real SurfaceMobile (rover
            // driving), or Approach (airless-body descent) section means the
            // vessel actually did something. (An empty section list is vacuously boring; the orbit
            // gate below and the no-event gates above carry the decision then.)
            if (segment.TrackSections != null)
            {
                for (int i = 0; i < segment.TrackSections.Count; i++)
                {
                    TrackSection sec = segment.TrackSections[i];
                    if (!IsBoringSection(sec, segment, double.NaN, ref passive))
                    {
                        keepReason = "non-boring-section:" + sec.environment;
                        return false;
                    }
                }
            }

            // Defense (load-bearing only when sections are sparse / missing but
            // orbital checkpoints exist): orbit elements must not have changed
            // between the segment's first and last orbital samples.
            if (!OrbitElementsUnchanged(segment, out string orbitReason))
            {
                keepReason = orbitReason;
                return false;
            }

            LogPassiveSignalsIgnored("IsNoOpSegment", segment, double.NaN, passive);
            return true;
        }

        /// <summary>
        /// Tail variant of <see cref="IsNoOpSegment"/> for the NO-SESSION
        /// committed-restore resume path (<c>ResumeCommittedActiveRecording</c>),
        /// where the recorder appends a live tail onto an EXISTING committed
        /// recording instead of creating a fresh segment recording. The committed
        /// history before <paramref name="sinceUT"/> (the live-resume anchor,
        /// <c>liveResumeSessionStartUT</c>) is NOT a no-op (it is the whole
        /// mission), so this only inspects content at or after the resume anchor:
        /// did the RESUME change anything?
        ///
        /// <para>Same "meaningful" definition as <see cref="IsNoOpSegment"/>, but
        /// every gate is filtered to <c>ut &gt;= sinceUT</c> (sections: any
        /// section whose <c>endUT &gt; sinceUT</c> that is non-boring; orbit:
        /// elements of the segment covering the resume anchor vs the last). A
        /// no-op result means the resume coasted/sat — reverting the clone to its
        /// committed original (which survives in <c>committedTrees</c>, copy-on-write)
        /// loses no replayable content. Dock targets / descendants are caught via
        /// the post-anchor Docked / Decoupled / branch part events.</para>
        ///
        /// <para><paramref name="sinceIsCommittedEnd"/>: the anchor is the committed
        /// recording's end instead of the resume. A promotion state event
        /// (<see cref="PartStateSeeder.EmitPromotionStateEvents"/>) can be stamped exactly there,
        /// the recording's last interesting moment, so one AT the anchor is the resume's account
        /// of how the vessel already stood and does not count; the resume's own first poll comes
        /// later.</para>
        /// </summary>
        internal static bool IsNoOpResumeTail(
            Recording segment, double sinceUT, out string keepReason,
            bool sinceIsCommittedEnd = false)
        {
            keepReason = null;

            if (segment == null)
            {
                keepReason = "segment-null";
                return false;
            }
            if (double.IsNaN(sinceUT))
            {
                // No resume anchor — cannot scope the tail; keep conservatively.
                keepReason = "no-resume-anchor";
                return false;
            }

            // A destruction is meaningful to the RESUME only if it happened WITHIN
            // the window. The destroyed terminal seals at the recording's end, so
            // scope these two gates by EndUT — unlike IsNoOpSegment (the session
            // path, where the segment IS the resume), the no-session caller runs
            // this tail check across EVERY recording in the restored clone,
            // including old committed debris destroyed in its ORIGINAL flight
            // (boosters / spent stages). Those end far before the resume anchor
            // (EndUT < sinceUT) and must NOT block the discard — otherwise every
            // real mission tree (which always carries destroyed debris) would
            // refuse to auto-discard a do-nothing resume. An in-window destruction
            // ends at EndUT >= sinceUT (and is independently caught by the scoped
            // Destroyed part event below).
            if (segment.EndUT >= sinceUT)
            {
                if (segment.VesselDestroyed)
                {
                    keepReason = "vessel-destroyed";
                    return false;
                }
                if (segment.TerminalStateValue == TerminalState.Destroyed)
                {
                    keepReason = "terminal-destroyed";
                    return false;
                }
            }

            var passive = new PassiveSignalTally();
            if (segment.PartEvents != null)
            {
                for (int i = 0; i < segment.PartEvents.Count; i++)
                {
                    PartEvent evt = segment.PartEvents[i];
                    if (sinceIsCommittedEnd && evt.ut == sinceUT
                        && PartStateSeeder.IsPromotionStateEvent(evt.eventType))
                    {
                        passive.StateSeeds++;
                        continue;
                    }
                    if (evt.ut >= sinceUT && IsMeaningfulPartEvent(evt, segment, ref passive))
                    {
                        keepReason = "part-event:" + evt.eventType;
                        return false;
                    }
                }
            }

            if (segment.SegmentEvents != null)
            {
                for (int i = 0; i < segment.SegmentEvents.Count; i++)
                {
                    SegmentEvent se = segment.SegmentEvents[i];
                    if (se.ut >= sinceUT && se.type != SegmentEventType.TimeJump
                        && !HeldPartTrack.IsHeldPartEvent(se.type) && !CableTrack.IsRestatement(se))
                    {
                        keepReason = "segment-event:" + se.type;
                        return false;
                    }
                }
            }

            if (segment.FlagEvents != null)
            {
                for (int i = 0; i < segment.FlagEvents.Count; i++)
                {
                    if (segment.FlagEvents[i].ut >= sinceUT)
                    {
                        keepReason = "flag-event";
                        return false;
                    }
                }
            }

            if (segment.CrewTakenOutAlive != null)
            {
                for (int i = 0; i < segment.CrewTakenOutAlive.Count; i++)
                {
                    if (segment.CrewTakenOutAlive[i] != null && segment.CrewTakenOutAlive[i].UT >= sinceUT)
                    {
                        keepReason = "crew-taken-out";
                        return false;
                    }
                }
            }

            // A lab paid science since the resume; a payout of the committed history does not count.
            if (LabPaidScience(segment, sinceUT, "IsNoOpResumeTail", GameStateStore.Events, out keepReason))
                return false;

            // Science data came aboard or left since the resume.
            if (ScienceDataMoved(segment, sinceUT, "IsNoOpResumeTail", out keepReason))
                return false;

            // A drive order given, changed or cancelled since the resume (BonVoyage).
            if (BonVoyageBridge.OrderChangedSince(segment, sinceUT))
            {
                keepReason = "drive-order";
                return false;
            }

            // Any track section that extends past the resume anchor must be boring.
            if (segment.TrackSections != null)
            {
                for (int i = 0; i < segment.TrackSections.Count; i++)
                {
                    TrackSection sec = segment.TrackSections[i];
                    if (sec.endUT > sinceUT
                        && !IsBoringSection(sec, segment, sinceUT, ref passive))
                    {
                        keepReason = "non-boring-section:" + sec.environment;
                        return false;
                    }
                }
            }

            // Orbit elements must not have changed across the resume window.
            if (!OrbitElementsUnchangedSince(segment, sinceUT, out string orbitReason))
            {
                keepReason = orbitReason;
                return false;
            }

            LogPassiveSignalsIgnored("IsNoOpResumeTail", segment, sinceUT, passive);
            return true;
        }

        /// <summary>
        /// Compares the first and last orbital samples drawn (in list order) from
        /// the segment's <see cref="Recording.OrbitSegments"/> and any
        /// <see cref="ReferenceFrame.OrbitalCheckpoint"/> track-section checkpoints.
        /// Returns true (unchanged) when there are fewer than two samples (nothing
        /// to compare — the boring-section gate carries the decision). A body
        /// change between first and last is treated as "changed" (an SOI crossing
        /// is a non-trivial trajectory event and the elements live in different
        /// frames).
        /// </summary>
        internal static bool OrbitElementsUnchanged(Recording segment, out string reason)
            => OrbitElementsUnchangedSince(segment, double.NaN, out reason);

        /// <summary>
        /// As <see cref="OrbitElementsUnchanged"/>, but when <paramref name="sinceUT"/>
        /// is finite only considers orbital samples whose segment extends past it
        /// (<c>endUT &gt; sinceUT</c>) — i.e. the orbit across a resume window,
        /// ignoring the committed history before the resume anchor. Used by the
        /// no-session committed-resume tail check.
        /// </summary>
        internal static bool OrbitElementsUnchangedSince(
            Recording segment, double sinceUT, out string reason)
        {
            reason = null;
            bool filtered = !double.IsNaN(sinceUT);

            // Collect every orbital sample with its UT, then compare the
            // earliest vs the latest by UT. OrbitSegments and OrbitalCheckpoint
            // checkpoints are gathered from two sources and concatenated, so
            // iteration order is NOT guaranteed to be UT-ascending — sort by UT
            // (startUT) before picking first/last so a changed orbit cannot
            // slip past via an out-of-order list.
            var samples = new List<(double ut, OrbitSample s)>();
            void Consider(OrbitSegment os)
            {
                // Skip segments entirely before the resume anchor (committed
                // history); keep ones overlapping or after it.
                if (filtered && os.endUT <= sinceUT)
                    return;
                samples.Add((os.startUT, new OrbitSample
                {
                    inc = os.inclination,
                    ecc = os.eccentricity,
                    sma = os.semiMajorAxis,
                    lan = os.longitudeOfAscendingNode,
                    aop = os.argumentOfPeriapsis,
                    body = os.bodyName,
                }));
            }

            if (segment.OrbitSegments != null)
            {
                for (int i = 0; i < segment.OrbitSegments.Count; i++)
                    Consider(segment.OrbitSegments[i]);
            }

            if (segment.TrackSections != null)
            {
                for (int i = 0; i < segment.TrackSections.Count; i++)
                {
                    TrackSection sec = segment.TrackSections[i];
                    if (sec.referenceFrame != ReferenceFrame.OrbitalCheckpoint
                        || sec.checkpoints == null)
                        continue;
                    for (int j = 0; j < sec.checkpoints.Count; j++)
                        Consider(sec.checkpoints[j]);
                }
            }

            if (samples.Count == 0)
                return true; // no orbital data — nothing to compare

            samples.SortCounted((a, b) => a.ut.CompareTo(b.ut));
            OrbitSample first = samples[0].s;
            OrbitSample last = samples[samples.Count - 1].s;

            if (!string.Equals(first.body, last.body, StringComparison.Ordinal))
            {
                reason = "orbit-body-change";
                return false;
            }

            double smaRef = Math.Max(Math.Abs(first.sma), 1.0);
            if (Math.Abs(last.sma - first.sma) / smaRef > OrbitSemiMajorAxisToleranceFraction)
            {
                reason = "orbit-sma-change";
                return false;
            }
            if (Math.Abs(last.ecc - first.ecc) > OrbitEccentricityToleranceAbs)
            {
                reason = "orbit-ecc-change";
                return false;
            }
            // The node of a level orbit and the periapsis of a round one point anywhere: the pull of a
            // docking magnet turns them by degrees and moves the ship by millimetres per second (todo
            // MAGNET-PULL-KEEPS-A-VISIT). So the plane is compared as a direction, and a turned
            // periapsis counts only where the orbit is long enough for it to move the ship.
            TrajectoryMath.OrbitDirections(
                first.inc, first.lan, first.aop, out Vector3d planeBefore, out Vector3d periapsisBefore);
            TrajectoryMath.OrbitDirections(
                last.inc, last.lan, last.aop, out Vector3d planeNow, out Vector3d periapsisNow);
            if (AngleDeg(planeBefore, planeNow) > OrbitAngleToleranceDeg)
            {
                reason = AngleDeltaDeg(first.inc, last.inc) > OrbitAngleToleranceDeg
                    ? "orbit-inc-change"
                    : "orbit-lan-change";
                return false;
            }
            if (AngleDeg(periapsisBefore, periapsisNow) > OrbitAngleToleranceDeg
                && (periapsisNow * last.ecc - periapsisBefore * first.ecc).magnitude > OrbitEccentricityToleranceAbs)
            {
                reason = "orbit-aop-change";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Whether a part event represents the player actually doing something to
        /// the vessel (so the segment must be KEPT). Distinct from
        /// <see cref="RecordingOptimizer.IsInertPartEventForTailTrim"/>, which
        /// treats <see cref="PartEventType.EngineShutdown"/> as non-inert (a
        /// shutdown marks end-of-burn for tail-trim) - wrong here: a coasting
        /// resumed segment carries zero-throttle / shutdown engine seeds at its
        /// start UT and those must NOT block a no-op discard.
        ///
        /// <para>The rule (owner ruling 2026-11-01): only the player acting on the
        /// vessel counts; motion the physics produces on its own does not. So:</para>
        /// <list type="bullet">
        /// <item>Structural / geometry events (decouple, destroy, dock, undock,
        /// parachute, deployables, gear, cargo, fairing, inventory) always count.</item>
        /// <item>Engine / RCS events count only when actively firing (positive
        /// throttle); their "off" transitions do not.</item>
        /// <item>Robotic motion counts for servos, hinges, pistons and rotors, but
        /// NOT for a wheel module (suspension compression, steering, motor): a
        /// parked rover's suspension wiggles by a millimetre with nobody driving,
        /// and a real drive is caught by the surface-motion gate instead
        /// (<see cref="IsBoringSection"/>). A trailer hitch (<see cref="HitchBend"/>) swings by itself
        /// too and does not count. An event whose module cannot be
        /// resolved still counts (conservative).</item>
        /// <item>"Off" transitions never count on their own: RoboticMotionStopped
        /// (the recorder also writes a synthetic one when it closes a recording).</item>
        /// <item>An EVA ragdoll start / end is a physics outcome; a kerbal that
        /// actually moved is caught by the surface-motion or environment gates.</item>
        /// <item>An EVA motion change (which animation the kerbal plays) never counts, for the same
        /// reason.</item>
        /// <item>An EvaJetpackDeployed at the owner's start UT is the promotion seed of a pack
        /// that was already out, so it does not count; a later one is the player's.</item>
        /// <item>A converter (lab, fuel cell, drill, ISRU) that starts or stops after the owner's
        /// start UT counts, as in <see cref="ParsekFlight.CountPlayerConverterToggles"/>, unless its
        /// event says that it switched itself (a drill whose ore or power ran out, an overheated ISRU;
        /// <see cref="ConverterSet.SwitchedThemselves"/>). An event of an older build never says so and
        /// counts.</item>
        /// <item>A ConverterActivated at the owner's start UT is the promotion seed of a part that
        /// was already running (<see cref="FlightRecorder.EmitConverterSeedEventsForPromotion"/>).
        /// It does not count: starting or stopping another converter of the part (a stock drill has
        /// three, an ISRU four) is an event of its own, <see cref="PartEventType.ConvertersChanged"/>,
        /// which counts. A seed without a value was written by a build that did not record that
        /// (<see cref="ConverterSet"/>); there it counts unless the part has exactly one converter
        /// (<see cref="CountConvertersOnPart"/>).</item>
        /// <item>A part state (parachute, deployable, gear, bay, wheel, shroud, fairing) at the
        /// owner's start UT is the promotion's account of how the vessel already stood
        /// (<see cref="PartStateSeeder.EmitPromotionStateEvents"/>), so it does not count either;
        /// the recorder's own first poll comes a physics frame later.</item>
        /// <item>A mod pose the module works by itself (Firespitter's slats, by speed and angle of
        /// attack) does not count; a flap, air brake or tilt the player set does.</item>
        /// <item>A kerbal's helmet going off or on never counts, like his lamp.</item>
        /// <item>A drain valve the player opened, set or shut counts: what it lets out leaves the ship. One
        /// that was open before, ran its tank empty or is only closed by the end of a recording does not
        /// (<see cref="DrainValveEvents.IsPlayerAct"/>).</item>
        /// <item>Cosmetic light / thermal-animation events never count, nor does a mod part's
        /// light that is an animation clip (<see cref="LightOnlyClips"/>).</item>
        /// </list>
        /// </summary>
        internal static bool IsMeaningfulPartEvent(PartEvent evt)
        {
            var ignored = new PassiveSignalTally();
            return IsMeaningfulPartEvent(evt, null, ref ignored);
        }

        /// <summary>
        /// As <see cref="IsMeaningfulPartEvent(PartEvent)"/>, resolving a robotic
        /// event's module against <paramref name="owner"/>'s vessel snapshots first
        /// (part prefab second), and counting what it ignores into
        /// <paramref name="passive"/> for the caller's summary line.
        /// </summary>
        internal static bool IsMeaningfulPartEvent(
            PartEvent evt, Recording owner, ref PassiveSignalTally passive)
        {
            // A drill whose ore or power ran out, an ISRU that overheated: nobody touched it.
            if (ConverterSet.SwitchedThemselves(evt))
            {
                passive.ConverterSelfSwitches++;
                return false;
            }

            switch (evt.eventType)
            {
                // Cosmetic only - never meaningful.
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                case PartEventType.LightBlinkEnabled:
                case PartEventType.LightBlinkDisabled:
                case PartEventType.LightBlinkRate:
                case PartEventType.ThermalAnimationHot:
                case PartEventType.ThermalAnimationCold:
                case PartEventType.ThermalAnimationMedium:
                    return false;

                // "Off" transitions - not activity on their own.
                case PartEventType.EngineShutdown:
                case PartEventType.RCSStopped:
                    return false;
                // Which nozzles of an RCS module fire: the power events carry the activity.
                case PartEventType.RCSNozzles:
                    return false;
                case PartEventType.RoboticMotionStopped:
                    passive.StopTransitions++;
                    return false;

                // Physics outcomes on an EVA kerbal, not input.
                case PartEventType.EvaRagdollStarted:
                case PartEventType.EvaRagdollEnded:
                    passive.Ragdoll++;
                    return false;
                // At the segment's start it is what changed before the segment (PartPaintPoll writes the
                // difference to the recording once); later the player painted.
                case PartEventType.PartRepainted:
                    if (owner == null || evt.ut > owner.StartUT + PartPaintPoll.PollSeconds) return true;
                    passive.StateSeeds++;
                    return false;
                // As the paint: DeployLimitPoll writes what a slider changed before the segment at its start.
                case PartEventType.DeployLimitSet:
                    if (owner == null || evt.ut > owner.StartUT + DeployLimitPoll.StartSlackSeconds) return true;
                    passive.StateSeeds++;
                    return false;
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed:
                    if (DrainValveEvents.IsPlayerAct(evt)) return true;
                    passive.StateSeeds++;
                    return false;
                // What the kerbal's body does. Walking shows as surface motion, a flag and an
                // experiment as events of their own; standing and fidgeting change nothing.
                case PartEventType.EvaMotionChanged:
                // His helmet, like his lamp.
                case PartEventType.KerbalHelmetSet:
                    return false;

                // The promotion seed (PartStateSeeder.EmitEvaStateSeedEvents) of a pack the
                // kerbal already had out when the segment began.
                case PartEventType.EvaJetpackDeployed:
                    if (owner != null && evt.ut <= owner.StartUT)
                    {
                        passive.JetpackSeeds++;
                        return false;
                    }
                    return true;

                // The promotion seed (FlightRecorder.EmitConverterSeedEventsForPromotion) of a
                // part that was already running when the segment began.
                case PartEventType.ConverterActivated:
                    if (owner != null && evt.ut <= owner.StartUT
                        && !RunningPartMayHideAToggle(evt, owner))
                    {
                        passive.StateSeeds++;
                        return false;
                    }
                    return true;
                case PartEventType.ConverterDeactivated:
                    if (owner != null && evt.ut <= owner.StartUT)
                    {
                        passive.StateSeeds++;
                        return false;
                    }
                    return true;

                // Engine / RCS firing - meaningful only at positive throttle.
                case PartEventType.EngineIgnited:
                case PartEventType.EngineThrottle:
                case PartEventType.RCSActivated:
                case PartEventType.RCSThrottle:
                    return evt.value > 0f;

                // A trailer hitch swings by itself; the drive that swings it is surface motion.
                case PartEventType.RoboticMotionStarted when HitchBend.IsChannel(evt.moduleIndex):
                case PartEventType.RoboticPositionSample when HitchBend.IsChannel(evt.moduleIndex):
                    passive.HitchBends++;
                    return false;

                // Robotic motion - meaningful unless the module is a wheel.
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticPositionSample:
                case PartEventType.RoboticSpinRate:
                    if (IsWheelRoboticEvent(evt, owner))
                    {
                        passive.WheelRobotic++;
                        return false;
                    }
                    return true;

                // Wing slats that come out and go in by the speed, a tank that shrinks as it empties:
                // nobody touched them. The state at the segment's start is the promotion's, as below.
                case PartEventType.ModulePoseSet when ModPartPoses.IsAutomaticEvent(evt):
                case PartEventType.ModuleClipPlayed when ModPartPoses.IsAutomaticEvent(evt):
                    passive.AutomaticPoses++;
                    return false;

                // A mod part's lights that are an animation clip: cosmetic like the lights above,
                // and a lab switches them by itself.
                case PartEventType.DeployableExtended when LightOnlyClips.IsLightEvent(evt, owner):
                case PartEventType.DeployableRetracted when LightOnlyClips.IsLightEvent(evt, owner):
                case PartEventType.CargoBayOpened when LightOnlyClips.IsLightEvent(evt, owner):
                case PartEventType.CargoBayClosed when LightOnlyClips.IsLightEvent(evt, owner):
                    passive.LightClips++;
                    return false;

                // Everything structural / geometry - meaningful, unless it is a promotion state
                // event stamped at the segment's start.
                default:
                    if (owner != null && evt.ut <= owner.StartUT
                        && PartStateSeeder.IsPromotionStateEvent(evt.eventType))
                    {
                        passive.StateSeeds++;
                        return false;
                    }
                    return true;
            }
        }

        /// <summary>
        /// Whether another converter of the part could have been switched without an event: only for a
        /// start seed without a value, from a build before <see cref="PartEventType.ConvertersChanged"/>,
        /// on a part that has not exactly one converter. No end state is at hand to compare with: the
        /// live flush copies events and trajectory, never the vessel's end snapshot.
        /// </summary>
        private static bool RunningPartMayHideAToggle(PartEvent seed, Recording owner)
        {
            if (seed.value > 0f)
                return false;
            int converters = CountConvertersOnPart(owner, seed.partPersistentId, seed.partName);
            if (converters == 1)
                return false;
            ParsekLog.Verbose("SwitchSegment",
                $"No-op check: '{seed.partName}' pid={seed.partPersistentId} was running at the start " +
                $"and has {(converters == 0 ? "an unknown number of" : converters.ToString(CultureInfo.InvariantCulture))} " +
                "converters, so a change to another one would not show; kept");
            return true;
        }

        /// <summary>
        /// Pure: how many converters the part carries in <paramref name="owner"/>'s snapshots (the
        /// start snapshot first; by part pid, then by part name), 0 when no snapshot tells. A
        /// converter is a MODULE that saved an <c>IsActivated</c> value: stock BaseConverter
        /// declares it as a persistent field (decompiled, KSP 1.12.5), so every converter module
        /// writes it, a mod's included. A module of another kind that saves the same key only
        /// raises the count, which keeps the segment.
        /// </summary>
        internal static int CountConvertersOnPart(Recording owner, uint partPid, string partName)
        {
            if (owner == null)
                return 0;
            int count = CountConvertersInSnapshot(owner.GhostVisualSnapshot, partPid, partName);
            return count > 0
                ? count
                : CountConvertersInSnapshot(owner.VesselSnapshot, partPid, partName);
        }

        private static int CountConvertersInSnapshot(
            ConfigNode vesselSnapshot, uint partPid, string partName)
        {
            ConfigNode[] parts = vesselSnapshot?.GetNodes("PART");
            if (parts == null)
                return 0;
            ConfigNode byName = null;
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode part = parts[i];
                if (part == null) continue;
                if (partPid != 0
                    && uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid)
                    && pid == partPid)
                    return CountConverterModules(part);
                if (byName == null && !string.IsNullOrEmpty(partName)
                    && string.Equals(part.GetValue("name"), partName, StringComparison.Ordinal))
                    byName = part;
            }
            return byName != null ? CountConverterModules(byName) : 0;
        }

        private static int CountConverterModules(ConfigNode part)
        {
            int count = 0;
            ConfigNode[] modules = part.GetNodes("MODULE");
            for (int i = 0; i < modules.Length; i++)
                if (modules[i] != null && modules[i].HasValue("IsActivated"))
                    count++;
            return count;
        }

        /// <summary>
        /// True when a robotic event's module resolves to a wheel module
        /// (<see cref="FlightRecorder.IsWheelRoboticModuleName"/>). The event
        /// carries the part's ROBOTIC ordinal (only robotic-classified modules
        /// counted, <see cref="FlightRecorder.CacheRoboticModules"/>), not the
        /// module name, so the name is looked up in the owner recording's vessel
        /// snapshots (by part pid, then by part name), then on the part prefab.
        /// Unresolved returns false, which keeps the event meaningful.
        /// </summary>
        internal static bool IsWheelRoboticEvent(PartEvent evt, Recording owner)
        {
            string moduleName = ResolveRoboticModuleName(evt, owner);
            return moduleName != null && FlightRecorder.IsWheelRoboticModuleName(moduleName);
        }

        internal static string ResolveRoboticModuleName(PartEvent evt, Recording owner)
        {
            if (owner != null)
            {
                if (TryResolveRoboticModuleNameFromSnapshot(owner.VesselSnapshot,
                        evt.partPersistentId, evt.partName, evt.moduleIndex, out string name)
                    || TryResolveRoboticModuleNameFromSnapshot(owner.GhostVisualSnapshot,
                        evt.partPersistentId, evt.partName, evt.moduleIndex, out name))
                    return name;
            }

            Func<string, IList<string>> prefabLookup =
                PrefabModuleNamesForTesting ?? LivePrefabModuleNames;
            IList<string> modules = prefabLookup(evt.partName);
            return RoboticModuleNameAtOrdinal(modules, evt.moduleIndex);
        }

        /// <summary>Test seam: replaces the live part-prefab module-name lookup.</summary>
        internal static Func<string, IList<string>> PrefabModuleNamesForTesting;

        /// <summary>
        /// Pure: the module name at robotic ordinal <paramref name="roboticOrdinal"/>
        /// of the PART in <paramref name="vesselSnapshot"/> whose persistentId is
        /// <paramref name="partPid"/>, else of the first PART named
        /// <paramref name="partName"/> (every instance of a part carries the same
        /// module list). False when neither resolves.
        /// </summary>
        internal static bool TryResolveRoboticModuleNameFromSnapshot(
            ConfigNode vesselSnapshot, uint partPid, string partName, int roboticOrdinal,
            out string moduleName)
        {
            moduleName = null;
            if (vesselSnapshot == null)
                return false;
            ConfigNode[] parts = vesselSnapshot.GetNodes("PART");
            if (parts == null || parts.Length == 0)
                return false;

            ConfigNode byName = null;
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode part = parts[i];
                if (part == null) continue;
                if (partPid != 0
                    && uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid)
                    && pid == partPid)
                {
                    moduleName = RoboticModuleNameAtOrdinal(ModuleNames(part), roboticOrdinal);
                    if (moduleName != null)
                        return true;
                }
                if (byName == null && !string.IsNullOrEmpty(partName)
                    && string.Equals(part.GetValue("name"), partName, StringComparison.Ordinal))
                    byName = part;
            }

            if (byName != null)
                moduleName = RoboticModuleNameAtOrdinal(ModuleNames(byName), roboticOrdinal);
            return moduleName != null;
        }

        private static List<string> ModuleNames(ConfigNode part)
        {
            var names = new List<string>();
            ConfigNode[] modules = part.GetNodes("MODULE");
            if (modules == null) return names;
            for (int i = 0; i < modules.Length; i++)
                names.Add(modules[i]?.GetValue("name"));
            return names;
        }

        /// <summary>Pure: the <paramref name="roboticOrdinal"/>-th robotic-classified
        /// name in <paramref name="moduleNames"/> (the recorder's own numbering), or
        /// null.</summary>
        internal static string RoboticModuleNameAtOrdinal(IList<string> moduleNames, int roboticOrdinal)
        {
            if (moduleNames == null || roboticOrdinal < 0)
                return null;
            int ordinal = 0;
            for (int i = 0; i < moduleNames.Count; i++)
            {
                string name = moduleNames[i];
                if (!FlightRecorder.IsRoboticModuleName(name)) continue;
                if (ordinal == roboticOrdinal)
                    return name;
                ordinal++;
            }
            return null;
        }

        private static IList<string> LivePrefabModuleNames(string partName)
        {
            if (string.IsNullOrEmpty(partName))
                return null;
            try
            {
                return LivePrefabModuleNamesCore(partName);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("SwitchSegment", "noop-prefab-lookup-failed-" + partName,
                    $"No-op check: prefab module lookup for '{partName}' threw " +
                    $"{ex.GetType().Name}: {ex.Message}; robotic event kept as meaningful", 30.0);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<string> LivePrefabModuleNamesCore(string partName)
        {
            AvailablePart info = PartLoader.getPartInfoByName(partName);
            Part prefab = info?.partPrefab;
            if (prefab == null || prefab.Modules == null)
                return null;
            var names = new List<string>(prefab.Modules.Count);
            for (int i = 0; i < prefab.Modules.Count; i++)
                names.Add(prefab.Modules[i]?.moduleName);
            return names;
        }

        /// <summary>A surface section counts as surface MOTION only when the vessel
        /// got at least this far (3D) from where the window started. Below it the
        /// SurfaceMobile label came from physics settling: a rover bouncing on its
        /// suspension after a load, a kerbal shuffling in place.</summary>
        internal const double SurfaceMotionMinDisplacementMeters = 1.0;

        /// <summary>
        /// Whether a track section shows the vessel doing nothing. ExoBallistic and
        /// SurfaceStationary are boring (<see cref="GhostPlaybackLogic.IsBoringEnvironment"/>);
        /// a SurfaceMobile section is boring too when the vessel never got
        /// <see cref="SurfaceMotionMinDisplacementMeters"/> from where the window
        /// started, measured across EVERY surface section of <paramref name="owner"/>
        /// in the window (<see cref="TryMeasureSurfaceDisplacement"/>): the recorder
        /// opens a SurfaceMobile section only after a 3 s debounce, so the start of a
        /// short drive sits in the SurfaceStationary section before it. Every other
        /// environment, a non-Absolute SurfaceMobile section, and a displacement that
        /// cannot be measured are not boring (conservative).
        /// </summary>
        internal static bool IsBoringSection(
            TrackSection sec, Recording owner, double sinceUT, ref PassiveSignalTally passive)
        {
            if (GhostPlaybackLogic.IsBoringEnvironment(sec.environment))
                return true;
            if (sec.environment != SegmentEnvironment.SurfaceMobile
                || sec.referenceFrame != ReferenceFrame.Absolute)
                return false;
            if (!passive.DisplacementMeasured)
            {
                passive.DisplacementMeasured = true;
                passive.DisplacementKnown =
                    TryMeasureSurfaceDisplacement(owner, sinceUT, out passive.DisplacementMeters);
            }
            if (!passive.DisplacementKnown
                || passive.DisplacementMeters >= SurfaceMotionMinDisplacementMeters)
                return false;
            passive.SurfaceSettleSections++;
            return true;
        }

        /// <summary>
        /// Pure over the Absolute frames of every surface section (SurfaceStationary
        /// and SurfaceMobile) of <paramref name="rec"/>, in UT order: the largest 3D
        /// distance (horizontal plus altitude) any frame in the window reaches from the
        /// window's reference position (the last surface frame at or before
        /// <paramref name="sinceUT"/>, else the first surface frame in the window;
        /// <paramref name="sinceUT"/> NaN = the whole recording). False when fewer than
        /// two frames are usable, the frames change body, or the body radius does not
        /// resolve.
        /// </summary>
        internal static bool TryMeasureSurfaceDisplacement(
            Recording rec, double sinceUT, out double maxMeters)
        {
            maxMeters = 0.0;
            if (rec?.TrackSections == null)
                return false;
            bool filtered = !double.IsNaN(sinceUT);

            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection sec = rec.TrackSections[i];
                if (!EnvironmentDetector.IsSurfaceEnvironment(sec.environment)
                    || sec.referenceFrame != ReferenceFrame.Absolute
                    || sec.frames == null)
                    continue;
                frames.AddRange(sec.frames);
            }
            frames.SortCounted((a, b) => a.ut.CompareTo(b.ut));

            int refIndex = -1;
            int firstInWindow = -1;
            for (int i = 0; i < frames.Count; i++)
            {
                if (filtered && frames[i].ut <= sinceUT)
                    refIndex = i;
                else if (firstInWindow < 0)
                    firstInWindow = i;
            }
            if (firstInWindow < 0)
                return false;
            if (refIndex < 0)
                refIndex = firstInWindow;
            if (frames.Count - refIndex < 2)
                return false;

            TrajectoryPoint reference = frames[refIndex];
            Func<string, double> radiusLookup = BodyRadiusForTesting ?? LiveBodyRadius;
            double radius = radiusLookup(reference.bodyName);
            if (double.IsNaN(radius) || radius <= 0.0)
                return false;

            for (int i = firstInWindow; i < frames.Count; i++)
            {
                TrajectoryPoint p = frames[i];
                if (!string.Equals(p.bodyName, reference.bodyName, StringComparison.Ordinal))
                    return false;
                double horizontal = SpawnCollisionDetector.SurfaceDistance(
                    reference.latitude, reference.longitude, p.latitude, p.longitude, radius);
                double vertical = p.altitude - reference.altitude;
                double d = Math.Sqrt(horizontal * horizontal + vertical * vertical);
                if (d > maxMeters)
                    maxMeters = d;
            }
            return true;
        }

        /// <summary>Test seam: replaces the live body-radius lookup.</summary>
        internal static Func<string, double> BodyRadiusForTesting;

        private static double LiveBodyRadius(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return double.NaN;
            try
            {
                return LiveBodyRadiusCore(bodyName);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("SwitchSegment", "noop-body-radius-failed-" + bodyName,
                    $"No-op check: body radius lookup for '{bodyName}' threw " +
                    $"{ex.GetType().Name}: {ex.Message}; surface section kept as motion", 30.0);
                return double.NaN;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double LiveBodyRadiusCore(string bodyName)
        {
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            return body != null ? body.Radius : double.NaN;
        }

        /// <summary>What a no-op check ignored as physics, not player input.</summary>
        internal struct PassiveSignalTally
        {
            public int WheelRobotic;
            public int StopTransitions;
            public int Ragdoll;
            public int JetpackSeeds;
            public int StateSeeds;
            public int AutomaticPoses;
            public int LightClips;
            public int ConverterSelfSwitches;
            public int HitchBends;
            public int SurfaceSettleSections;
            public bool DisplacementMeasured;
            public bool DisplacementKnown;
            public double DisplacementMeters;

            public bool Any => WheelRobotic > 0 || StopTransitions > 0 || Ragdoll > 0
                || JetpackSeeds > 0 || StateSeeds > 0 || AutomaticPoses > 0 || LightClips > 0 || ConverterSelfSwitches > 0 || HitchBends > 0
                || SurfaceSettleSections > 0;
        }

        private static void LogPassiveSignalsIgnored(
            string check, Recording rec, double sinceUT, PassiveSignalTally passive)
        {
            if (!passive.Any)
                return;
            ParsekLog.Verbose("SwitchSegment",
                $"{check}: no-op despite passive signals rec={rec?.RecordingId ?? "<null>"} " +
                $"sinceUT={(double.IsNaN(sinceUT) ? "none" : sinceUT.ToString("R", CultureInfo.InvariantCulture))} " +
                $"wheelRobotic={passive.WheelRobotic} stopTransitions={passive.StopTransitions} " +
                $"ragdoll={passive.Ragdoll} jetpackSeeds={passive.JetpackSeeds} stateSeeds={passive.StateSeeds} automaticPoses={passive.AutomaticPoses} lightClips={passive.LightClips} converterSelfSwitches={passive.ConverterSelfSwitches} hitchBends={passive.HitchBends} settleSections={passive.SurfaceSettleSections} " +
                $"surfaceMoveM={(passive.DisplacementKnown ? passive.DisplacementMeters.ToString("F2", CultureInfo.InvariantCulture) : "n/a")}");
        }

        private static double AngleDeg(Vector3d a, Vector3d b)
        {
            return Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b)) * 180.0 / Math.PI;
        }

        /// <summary>Smallest absolute difference between two angles (degrees),
        /// accounting for 360-degree wraparound.</summary>
        private static double AngleDeltaDeg(double a, double b)
        {
            double d = Math.Abs(a - b) % 360.0;
            return d > 180.0 ? 360.0 - d : d;
        }
    }
}
