using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// PURE helpers for the looped re-aim LANDING descent trigger (docs/dev/plans/reaim-descent-trigger.md).
    ///
    /// <para>A re-aimed landing's transfer is shorter than recorded, so the conic/icon arrives at the
    /// destination early and the icon then circles the (periodic) parking ellipse for the whole
    /// ~|captureShift| gap before the body-fixed deorbit->reentry->landing polyline (pinned to its recorded
    /// loop-clock slot) is reached. The DESCENT TRIGGER detaches the descent from the recorded loop clock:
    /// the icon circles the loiter freely until the FIRST live moment the destination body's rotation phase
    /// equals the recorded deorbit rotation phase (so the body-fixed descent connects to the parking orbit
    /// AND lands on the EXACT recorded site), then the recorded descent clip plays forward from there.</para>
    ///
    /// <para>The destination body's rotation angle is a deterministic function of UT with period
    /// <c>T_rot = CelestialBody.rotationPeriod</c> (sidereal): <c>angle(UT) = angle(UT + N*T_rot)</c> for any
    /// integer N. So the live rotation equals the recorded deorbit rotation iff
    /// <c>currentUT ≡ recordedDeorbitUT (mod T_rot)</c>. That is the alignment condition - no recorded
    /// rotation angle is stored or needed; the recorded quantity is the deorbit UT.</para>
    ///
    /// <para>These helpers are pure (no Unity) so the trigger math is xUnit-testable. The live wiring
    /// (resolving <c>entryUT</c> from the loop phase and remapping the descent member's head in the shared
    /// loop-clock resolver) lives in <see cref="GhostPlaybackLogic"/>.</para>
    /// </summary>
    internal static class DescentTrigger
    {
        /// <summary>
        /// Default seam epsilon (seconds) for descent MEMBER SELECTION: a member qualifies when its
        /// window starts at/after the transfer member's last target-body conic end within this
        /// tolerance, which absorbs sub-second seam jitter. Extracted from the method-local const in
        /// <c>MissionLoopUnitBuilder</c> (M-A7) so the render-composition manifest can export it by
        /// name and the Python verifier can pin it. It is the DEFAULT for
        /// <see cref="SelectDescentMemberIndices"/> / <see cref="EvaluateEngage"/>, both of which
        /// still take the epsilon as a parameter.
        ///
        /// <para>NOTE: the sibling 1.0 s literals at <c>MissionLoopUnitBuilder.FindLegStartUT</c> and
        /// in <c>CrossMemberSeamStitcher</c> are deliberately NOT unified onto this constant yet -
        /// whether they are one tolerance or three is an open audit (M-A7 follow-up).</para>
        /// </summary>
        internal const double DefaultSeamEpsSeconds = 1.0;

        /// <summary>
        /// The first live UT at or after <paramref name="entryUT"/> (loiter entry) whose destination-body
        /// rotation phase equals the recorded deorbit rotation phase, i.e. the smallest
        /// <c>t &gt;= entryUT</c> with <c>t ≡ recordedDeorbitUT (mod rotationPeriod)</c>. The result lies in
        /// <c>[entryUT, entryUT + rotationPeriod)</c> - the loiter waits at most one destination day,
        /// however many parking revolutions that spans. NaN (no trigger) for NaN / non-positive
        /// <paramref name="rotationPeriod"/> or NaN inputs.
        ///
        /// <para><paramref name="siteAlignOffsetSeconds"/> (default 0 = the shipped behavior): the S4
        /// arrival re-stitch congruence offset (<see cref="ArrivalRestitch.SiteAlignOffsetSeconds"/>).
        /// When the in-SOI arrival chain was rotated by theta about the destination's spin axis, the
        /// deorbit point's inertial bearing moved by theta, so the body-fixed recorded site rotates
        /// under it theta/omega_rot seconds LATER in the rotation cycle: the congruence target becomes
        /// <c>recordedDeorbitUT + offset (mod rotationPeriod)</c>. ONLY the congruence moves - the
        /// descent head elsewhere stays anchored at <c>recordedDeorbitUT</c>, so the clip and the
        /// touchdown lat/lon are untouched (the recorded-site invariant). A non-finite offset is
        /// sanitized to 0 (shipped behavior), never a hidden descent.</para>
        /// </summary>
        internal static double ComputeRotationAlignedTriggerUT(
            double entryUT, double recordedDeorbitUT, double rotationPeriod,
            double siteAlignOffsetSeconds = 0.0)
        {
            if (double.IsNaN(entryUT) || double.IsNaN(recordedDeorbitUT) || double.IsNaN(rotationPeriod)
                || double.IsInfinity(entryUT) || double.IsInfinity(recordedDeorbitUT)
                || double.IsInfinity(rotationPeriod) || rotationPeriod <= 0.0)
                return double.NaN;
            double offset = double.IsNaN(siteAlignOffsetSeconds) || double.IsInfinity(siteAlignOffsetSeconds)
                ? 0.0 : siteAlignOffsetSeconds;

            // Seconds from entryUT forward to the next UT congruent to recordedDeorbitUT + offset
            // (mod rotationPeriod). C#'s % can be negative; normalize into [0, rotationPeriod).
            double phase = (recordedDeorbitUT + offset - entryUT) % rotationPeriod;
            if (phase < 0.0) phase += rotationPeriod;
            return entryUT + phase;
        }

        /// <summary>
        /// How far (degrees of destination rotation, 0 to 180) a trigger lands the descent off the
        /// recorded site: the distance of <c>triggerUT - recordedDeorbitUT - siteAlignOffset</c> from a
        /// whole number of destination rotations. The offset is the S4 re-stitch's: in a window whose
        /// arrival chain was turned by theta, the deorbit point is turned too, so the recorded site is
        /// under it theta / 360 of a rotation later, and a trigger there reads 0. A non-finite offset is
        /// 0, as in <see cref="ComputeRotationAlignedTriggerUT"/>. NaN for a degenerate rotation period or
        /// non-finite UTs. Pure.
        /// </summary>
        internal static double SiteRotationResidualDeg(
            double triggerUT, double recordedDeorbitUT, double rotationPeriod, double siteAlignOffsetSeconds)
        {
            if (double.IsNaN(rotationPeriod) || double.IsInfinity(rotationPeriod) || rotationPeriod <= 0.0)
                return double.NaN;
            double offset = double.IsNaN(siteAlignOffsetSeconds) || double.IsInfinity(siteAlignOffsetSeconds)
                ? 0.0 : siteAlignOffsetSeconds;
            double r = ((triggerUT - recordedDeorbitUT - offset) % rotationPeriod + rotationPeriod) % rotationPeriod;
            return 360.0 * Math.Min(r, rotationPeriod - r) / rotationPeriod;
        }

        /// <summary>
        /// The descent member's RE-ANCHORED playback head at <paramref name="currentUT"/>: once the trigger
        /// has fired (<c>currentUT &gt;= triggerUT</c>), the recorded descent clip plays forward verbatim from
        /// its recorded deorbit UT at the live rate, <c>recordedDeorbitUT + (currentUT - triggerUT)</c>.
        /// STRICTLY FORWARD / monotone in <paramref name="currentUT"/> (never &lt; recordedDeorbitUT), so it
        /// can never feed an earlier UT to the insert-only arrival hold (freeze-free by construction). Returns
        /// NaN before the trigger (the descent is still hidden; the icon circles the loiter). NaN inputs ->
        /// NaN.
        /// </summary>
        internal static double ComputeDescentEffectiveHeadUT(
            double currentUT, double triggerUT, double recordedDeorbitUT)
        {
            if (double.IsNaN(currentUT) || double.IsNaN(triggerUT) || double.IsNaN(recordedDeorbitUT))
                return double.NaN;
            if (currentUT < triggerUT)
                return double.NaN; // not yet triggered - descent stays hidden, icon loiters
            return recordedDeorbitUT + (currentUT - triggerUT);
        }

        /// <summary>The phase of the descent-capable member's head this frame (see
        /// <see cref="ComputeDescentMemberHead"/>).</summary>
        internal enum DescentHeadPhase
        {
            /// <summary>The descent trigger is not applicable this frame (degenerate inputs, or the icon has
            /// not yet reached the parking-orbit deorbit point) - the caller keeps the NORMAL loop-clock head
            /// (launch / transfer / parking-conic ride). <c>head</c> is NaN.</summary>
            Inert,
            /// <summary>Waiting for the descent alignment: the icon CIRCLES the (shifted) parking conic.
            /// <c>head</c> is the circling head on the conic's last revolution.</summary>
            Loiter,
            /// <summary>Triggered: the recorded deorbit-&gt;reentry-&gt;landing clip plays forward verbatim.
            /// <c>head</c> is the re-anchored descent head.</summary>
            Descent,
            /// <summary>The descent clip has finished THIS cycle (landed) - the caller HIDES the member until
            /// the next loop. <c>head</c> is NaN.</summary>
            Done,
        }

        /// <summary>
        /// The looped re-aim LANDING member's HEAD this frame, detaching the deorbit-&gt;reentry-&gt;landing clip
        /// from the recorded loop clock and re-anchoring it to the first rotation-aligned moment after the icon
        /// reaches the parking-orbit deorbit point (docs/dev/plans/reaim-descent-trigger.md). One head drives
        /// BOTH the icon (rides the OrbitSegment containing the head) and the body-fixed descent polyline (the
        /// per-leg <c>ShouldDrawLegAtHeadUT</c> gate), so this one remap moves both coherently.
        ///
        /// <para>Geometry of the gap (the bug): PR #1177 shifts the target-body parking CONIC EARLIER by
        /// <paramref name="captureShiftSeconds"/> (negative) so it meets the early-arriving re-aimed transfer.
        /// <see cref="ReaimSegmentAssembler.ShiftInTime"/> shifts startUT/endUT/epoch together (phase preserved),
        /// so the shifted conic covers recorded <c>[arrival, deorbit] + captureShift</c> and its END (UT
        /// <c>deorbit + captureShift</c>) is at the SAME orbital phase as the recorded deorbit point. The
        /// body-fixed descent is NOT shifted (pinned at recorded <c>deorbit</c>), so the icon rides the conic,
        /// reaches the deorbit point at <c>deorbitLive_N + captureShift</c>, then there is a ~|captureShift| gap
        /// before the recorded descent UT - the gap the icon used to sit frozen across while the descent drew at
        /// the wrong rotation.</para>
        ///
        /// <para>The remap, per cycle N (stateless - everything derives from the loop clock):
        /// <list type="bullet">
        /// <item><b>entryUT</b> = <c>deorbitLive_N + captureShiftSeconds</c> where
        ///   <c>deorbitLive_N = phaseAnchorUT + N*cadence + (recordedDeorbitUT - spanStartUT)</c>: the live UT the
        ///   icon reaches the deorbit point on the shifted conic.</item>
        /// <item><b>triggerUT</b> = <see cref="ComputeRotationAlignedTriggerUT"/>(entryUT, recordedDeorbitUT,
        ///   rotationPeriod): the first live UT at/after entry whose body rotation equals the recorded deorbit
        ///   rotation (landing at the EXACT recorded site).</item>
        /// <item><c>currentUT &lt; entryUT</c> -&gt; <see cref="DescentHeadPhase.Inert"/> (normal loop clock).</item>
        /// <item><c>entryUT &lt;= currentUT &lt; triggerUT</c> -&gt; <see cref="DescentHeadPhase.Loiter"/>: head
        ///   circles the shifted conic's last rev, ANCHORED to triggerUT so the icon reaches the deorbit point
        ///   (conicEnd) EXACTLY at the handoff: <c>conicEnd - ((triggerUT - currentUT) mod parkingPeriod)</c>,
        ///   <c>conicEnd = recordedDeorbitUT + captureShiftSeconds</c>. The icon orbits as many revs as needed;
        ///   only the final partial rev retimes (imperceptibly), so the transition is SMOOTH (icon at the deorbit
        ///   point) with the EXACT recorded site - no T_park/T_rot beat-search, no fallback hop.</item>
        /// <item><c>currentUT &gt;= triggerUT</c> -&gt; the descent head
        ///   <c>recordedDeorbitUT + (currentUT - triggerUT)</c>: <see cref="DescentHeadPhase.Descent"/> while
        ///   <c>&lt;= descentEndUT</c>, else <see cref="DescentHeadPhase.Done"/> (landed; hide until next loop).</item>
        /// </list></para>
        ///
        /// <para>Returns <see cref="DescentHeadPhase.Inert"/> (head NaN) for any degenerate input
        /// (NaN, non-positive <paramref name="rotationPeriod"/> / <paramref name="parkingPeriod"/>,
        /// <paramref name="descentEndUT"/> &lt; <paramref name="recordedDeorbitUT"/>), so the caller stays
        /// byte-identical to the no-trigger path. Pure; no Unity (xUnit-testable).</para>
        /// </summary>
        internal static DescentHeadPhase ComputeDescentMemberHead(
            double currentUT,
            long cycleIndex,
            double phaseAnchorUT,
            double cadenceSeconds,
            double spanStartUT,
            double recordedDeorbitUT,
            double descentEndUT,
            double rotationPeriod,
            double parkingPeriod,
            double captureShiftSeconds,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            out double head,
            double siteAlignOffsetSeconds = 0.0)
        {
            head = double.NaN;

            // Degenerate guard: any bad input -> Inert (caller keeps the normal loop-clock head).
            if (double.IsNaN(currentUT) || double.IsNaN(phaseAnchorUT) || double.IsNaN(cadenceSeconds)
                || double.IsNaN(spanStartUT) || double.IsNaN(recordedDeorbitUT) || double.IsNaN(descentEndUT)
                || double.IsNaN(captureShiftSeconds)
                || double.IsNaN(rotationPeriod) || double.IsInfinity(rotationPeriod) || rotationPeriod <= 0.0
                || double.IsNaN(parkingPeriod) || double.IsInfinity(parkingPeriod) || parkingPeriod <= 0.0
                || cadenceSeconds <= 0.0 || cycleIndex < 0
                || descentEndUT < recordedDeorbitUT)
                return DescentHeadPhase.Inert;

            ComputeDescentTiming(
                cycleIndex, phaseAnchorUT, cadenceSeconds, spanStartUT, recordedDeorbitUT, rotationPeriod,
                captureShiftSeconds, loiterCuts, out double conicEnd, out double entryUT, out double triggerUT,
                siteAlignOffsetSeconds);

            if (currentUT < entryUT)
                return DescentHeadPhase.Inert; // icon still launching / transferring / riding the parking conic

            if (double.IsNaN(triggerUT))
                return DescentHeadPhase.Inert; // defensive: degenerate trigger -> no remap

            if (currentUT < triggerUT)
            {
                // WAIT: circle the shifted conic's last revolution. conicEnd (UT recordedDeorbitUT +
                // captureShift) is the deorbit point on the conic - ShiftInTime preserved the orbital phase, so
                // it is the SAME position as the recorded deorbit point the descent starts from.
                //
                // ANCHOR THE CIRCLING TO triggerUT (not entryUT) so the icon reaches conicEnd (the deorbit
                // point) EXACTLY at the handoff: head = conicEnd - ((triggerUT - currentUT) mod parkingPeriod).
                // The earlier revs are uniform; only the final partial rev retimes (imperceptibly - timing is
                // irrelevant, only the geometry matters), giving a SMOOTH transition with the EXACT recorded
                // site and no T_park/T_rot beat-search, no tolerance, no fallback hop. At triggerUT- the head
                // -> conicEnd (deorbit point); the Descent branch then continues from recordedDeorbitUT (same
                // orbital position), so the icon is position-continuous across the seam.
                double toTrigger = (triggerUT - currentUT) % parkingPeriod;
                if (toTrigger < 0.0) toTrigger += parkingPeriod; // defensive (triggerUT > currentUT here, so > 0)
                head = conicEnd - toTrigger;
                return DescentHeadPhase.Loiter;
            }

            // TRIGGERED: play the recorded descent clip forward at the live rate.
            double descentHead = recordedDeorbitUT + (currentUT - triggerUT);
            if (descentHead > descentEndUT)
                return DescentHeadPhase.Done; // landed - hide the member until the next loop

            head = descentHead;
            return DescentHeadPhase.Descent;
        }

        /// <summary>
        /// PURE descent timing for cycle <paramref name="cycleIndex"/>: the shifted-conic deorbit point
        /// (<paramref name="conicEnd"/>), the live UT the icon reaches it (<paramref name="entryUT"/>), and the
        /// rotation-aligned handoff UT (<paramref name="triggerUT"/>). Shared by <see cref="ComputeDescentMemberHead"/>
        /// (the head dispatch) and the observability trace (the window bounds), so both agree on the timing. The
        /// descent RENDER window is then <c>[triggerUT, triggerUT + (descentEndUT - recordedDeorbitUT)]</c>.
        /// </summary>
        internal static void ComputeDescentTiming(
            long cycleIndex, double phaseAnchorUT, double cadenceSeconds, double spanStartUT,
            double recordedDeorbitUT, double rotationPeriod, double captureShiftSeconds,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            out double conicEnd, out double entryUT, out double triggerUT,
            double siteAlignOffsetSeconds = 0.0)
        {
            // conicEnd lands in the recorded TRANSFER region (captureShift is large + negative), so only
            // LAUNCH-side loiter cuts precede it - CompressSpanUT subtracts exactly those (the destination cut,
            // after arrival, contributes 0). Null cuts -> identity.
            conicEnd = recordedDeorbitUT + captureShiftSeconds;
            double entryOffset = GhostPlaybackLogic.CompressSpanUT(conicEnd, loiterCuts) - spanStartUT;
            entryUT = phaseAnchorUT + cycleIndex * cadenceSeconds + entryOffset;
            triggerUT = ComputeRotationAlignedTriggerUT(
                entryUT, recordedDeorbitUT, rotationPeriod, siteAlignOffsetSeconds);
        }

        /// <summary>
        /// The TRANSFER member's re-anchored DEORBIT-tail head this frame (I1 - "the descent renders
        /// disconnected from the loiter"). The recorded deorbit/approach legs that lead DOWN TO the seam
        /// (recordedDeorbit) live INSIDE the transfer member, not in the descent set, so they normally play on
        /// the raw loop clock at the stale (~|captureShift|-earlier) arrival slot and never render re-anchored -
        /// the descent (post-seam, 49km-&gt;surface) floats with no visible connection from the loiter/parking
        /// down to it. This swept head joins those pre-seam deorbit legs to the descent member's first head AT
        /// the trigger so the line draws continuous loiter -&gt; deorbit -&gt; entry -&gt; surface.
        ///
        /// <para>The head is the SAME forward-only re-anchor the descent member uses
        /// (<c>recordedDeorbitUT + (currentUT - triggerUT)</c>), but it is exposed ONLY while the unit is in the
        /// <see cref="DescentHeadPhase.Loiter"/> phase. During Loiter <c>currentUT &lt; triggerUT</c>, so this
        /// head is &lt; <paramref name="recordedDeorbitUT"/> (= the seam): it sweeps the PRE-seam deorbit legs
        /// and rises toward the seam as <c>currentUT -&gt; triggerUT</c>, reaching it exactly at the trigger -
        /// the same value the descent member's first head takes there, giving seam continuity.</para>
        ///
        /// <para>Returns true (with <paramref name="deorbitHead"/> set) ONLY during Loiter. In every other phase
        /// it returns false / NaN: Inert (the icon has not reached the deorbit point yet), Descent (the transfer
        /// member is HIDDEN by the verified handoff and the descent member owns the entry leg, so a Descent-phase
        /// deorbit head is both unreachable and unnecessary), and Done. Degenerate inputs collapse to Inert via
        /// <see cref="ComputeDescentMemberHead"/>, so they also return false - byte-identical to the no-trigger
        /// path. Pure; no Unity (xUnit-testable).</para>
        /// </summary>
        internal static bool TryComputeTransferDeorbitHead(
            double currentUT,
            long cycleIndex,
            double phaseAnchorUT,
            double cadenceSeconds,
            double spanStartUT,
            double recordedDeorbitUT,
            double descentEndUT,
            double rotationPeriod,
            double parkingPeriod,
            double captureShiftSeconds,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            out double deorbitHead,
            double siteAlignOffsetSeconds = 0.0)
        {
            deorbitHead = double.NaN;

            // Classify the unit's descent phase via the SAME pure helper the descent member uses (degenerate
            // inputs -> Inert -> false here, so the gate is byte-identical-off).
            DescentHeadPhase phase = ComputeDescentMemberHead(
                currentUT, cycleIndex, phaseAnchorUT, cadenceSeconds, spanStartUT,
                recordedDeorbitUT, descentEndUT, rotationPeriod, parkingPeriod, captureShiftSeconds,
                loiterCuts, out _, siteAlignOffsetSeconds);

            if (phase != DescentHeadPhase.Loiter)
                return false;

            // Same triggerUT the descent member re-anchors on (ComputeDescentTiming is the shared source).
            ComputeDescentTiming(
                cycleIndex, phaseAnchorUT, cadenceSeconds, spanStartUT, recordedDeorbitUT, rotationPeriod,
                captureShiftSeconds, loiterCuts, out _, out _, out double triggerUT,
                siteAlignOffsetSeconds);
            if (double.IsNaN(triggerUT))
                return false; // defensive: degenerate trigger -> no re-anchor (Loiter implies a valid trigger)

            // Forward-only join: < recordedDeorbitUT during Loiter (currentUT < triggerUT), -> recordedDeorbitUT
            // at the trigger (the descent member's first head), so the deorbit legs sweep down to and meet the seam.
            deorbitHead = recordedDeorbitUT + (currentUT - triggerUT);
            return true;
        }

        /// <summary>
        /// Per-leg head pairing for I1: the head to gate ONE transfer leg with. A DEORBIT-TAIL leg (the
        /// contiguous Duna approach legs ending at/below the seam, identified by the caller and signalled via
        /// <paramref name="deorbitTailLegEligible"/>) gates on the re-anchored <paramref name="deorbitHead"/>
        /// (computed by <see cref="TryComputeTransferDeorbitHead"/>); every other leg keeps the normal
        /// <paramref name="loopHeadUT"/> (byte-identical). When <paramref name="deorbitTailLegEligible"/> is
        /// false (no Loiter-phase deorbit head, or the leg is not a deorbit-tail leg) the loop head is returned
        /// unchanged, so non-transfer recordings and every non-Loiter phase reach the identical gate as today.
        /// Pure; xUnit-testable without Unity.
        /// </summary>
        internal static double ResolveTransferLegHeadUT(
            double legEndUT, double seamUT, double epsSeconds, double loopHeadUT,
            double deorbitHead, bool deorbitTailLegEligible)
        {
            return (deorbitTailLegEligible && legEndUT <= seamUT + epsSeconds)
                ? deorbitHead
                : loopHeadUT;
        }

        // === Observability: descent-render lifecycle trace (always-on, bounded per cycle) ===============
        // The decision-side complement to the MapRenderProbe truth-side tracer: the probe can only observe a
        // ghost that was CREATED, but a descent member is hidden (never created) until its short render window,
        // which at high warp is skipped between frames - so the probe sees nothing and the only evidence is here.
        // This trace states, per loop cycle, EXACTLY ONE of: the window bounds (WindowOpened, at the first Loiter
        // frame), that the descent actually RENDERED (the first Descent frame = proof it was sampled), or that it
        // was SKIPPED (Done reached with no Descent frame = the warp stepped over the whole window). Bounded to a
        // few lines per cycle, so it is Info/Warn (always on), not gated behind mapRenderTracing.

        /// <summary>The descent-render lifecycle event for one resolver frame (see <see cref="ClassifyDescentRenderEvent"/>).</summary>
        internal enum DescentRenderEvent
        {
            /// <summary>Nothing to emit this frame (already emitted for this cycle, or an unremarkable phase).</summary>
            None,
            /// <summary>First Loiter frame of the cycle — the descent window is now known; emit its bounds.</summary>
            WindowOpened,
            /// <summary>First Descent frame of the cycle — the descent was actually sampled (it rendered).</summary>
            Rendered,
            /// <summary>Done reached with no Descent frame this cycle — the render window was skipped (warp).</summary>
            Skipped,
            /// <summary>
            /// The head LEFT the Descent phase AFTER it had rendered this cycle, but BEFORE reaching Done
            /// (i.e. it fell back to Loiter or Inert mid-clip). This is the "descent got cancelled / the icon
            /// moved back onto the loiter trajectory" symptom: the descent member is hidden again, its ghost is
            /// torn down (a <c>mission-loop-out-of-window</c> destroy on the [GhostMap] tag), and the loiter
            /// member's conic carries the icon. Without this event the revert is INVISIBLE on the descent tag
            /// (Rendered already fired, Skipped is suppressed once DescentSeen latches), so the lifecycle could
            /// not be reconstructed from the log. Emitted at most once per cycle.
            /// </summary>
            Reverted,
        }

        /// <summary>Per-unit lifecycle state for <see cref="ClassifyDescentRenderEvent"/> (one struct per loop unit).</summary>
        internal struct DescentTraceState
        {
            internal long Cycle;
            internal bool Started;       // false until the first call (so cycle 0 is not treated as a transition)
            internal bool WindowLogged;
            internal bool DescentSeen;
            internal bool DoneLogged;
            // Set once the Reverted event has fired this cycle (head left Descent after rendering, before Done),
            // so the revert is reported at most once per cycle even though the resolver is called many times.
            internal bool RevertLogged;
            // The previous DISTINCT frame's currentUT (managed by DescentRenderTrace.Note, NOT by
            // ClassifyDescentRenderEvent). Lets the Skipped line report the exact frame STEP that crossed the
            // window, so "skipped" can be distinguished from "the resolver simply was not called there".
            internal double LastUT;
            internal bool HaveLastUT;
        }

        /// <summary>
        /// PURE per-frame classification of the descent-render lifecycle, advancing <paramref name="s"/> and
        /// returning the single event (if any) to log. Idempotent within a cycle and across the multiple resolver
        /// call sites per frame: once an event has fired for a cycle it returns <see cref="DescentRenderEvent.None"/>.
        /// A new cycle resets the per-cycle flags. No Unity, no logging (testable).
        /// </summary>
        internal static DescentRenderEvent ClassifyDescentRenderEvent(
            ref DescentTraceState s, long cycle, DescentHeadPhase phase)
        {
            if (!s.Started || cycle != s.Cycle)
            {
                s.Started = true;
                s.Cycle = cycle;
                s.WindowLogged = false;
                s.DescentSeen = false;
                s.DoneLogged = false;
                s.RevertLogged = false;
            }

            if (phase == DescentHeadPhase.Descent && !s.DescentSeen)
            {
                s.DescentSeen = true;
                return DescentRenderEvent.Rendered;
            }
            // REVERT: the head had already rendered this cycle (DescentSeen) but is now back in a NON-terminal
            // pre-descent phase (Loiter or Inert) rather than progressing to Done. That is the user-reported
            // "descent got cancelled and the icon moved back onto the loiter trajectory" symptom - the descent
            // member hides again and its ghost is torn down. Surface it ONCE per cycle so the revert is greppable
            // on the [ReaimDescent] tag instead of vanishing into a generic out-of-window ghost destroy. A clean
            // Descent -> Done finish (the normal landing) is NOT a revert and is excluded below.
            if (s.DescentSeen && !s.RevertLogged
                && (phase == DescentHeadPhase.Loiter || phase == DescentHeadPhase.Inert))
            {
                s.RevertLogged = true;
                return DescentRenderEvent.Reverted;
            }
            if (phase == DescentHeadPhase.Done && !s.DescentSeen && !s.DoneLogged)
            {
                s.DoneLogged = true;
                return DescentRenderEvent.Skipped;
            }
            if (phase == DescentHeadPhase.Loiter && !s.WindowLogged)
            {
                s.WindowLogged = true;
                return DescentRenderEvent.WindowOpened;
            }
            return DescentRenderEvent.None;
        }

        /// <summary>
        /// One candidate member's identity for descent-set selection (see
        /// <see cref="SelectDescentMemberIndices"/>).
        /// </summary>
        internal readonly struct MemberArrivalInfo
        {
            internal MemberArrivalInfo(int committedIndex, double startUT, string body)
            {
                CommittedIndex = committedIndex;
                StartUT = startUT;
                Body = body;
            }

            /// <summary>The member's committed-recording-list index.</summary>
            internal int CommittedIndex { get; }

            /// <summary>The member's recorded window start UT.</summary>
            internal double StartUT { get; }

            /// <summary>The destination/body the member's trajectory is on (its first recorded body), or null.</summary>
            internal string Body { get; }
        }

        /// <summary>
        /// PURE selection of the "descent" member SET for a re-aim looped arrival: the post-parking
        /// body-fixed clip members (deorbit-&gt;reentry-&gt;landing for a surface mission, OR the
        /// rendezvous/docking approach for an orbital one). In a multi-recording chain the through-line
        /// continues PAST the destination arrival as one or more separate committed recordings, each a
        /// member; these are the members the descent trigger must re-anchor (the transfer member only
        /// carries the in-orbit capture/parking conics up to <paramref name="seamUT"/>).
        ///
        /// <para>A member is selected iff its window starts at/after <paramref name="seamUT"/> (the transfer
        /// member's last target-body conic end == the destination-arrival boundary, within
        /// <paramref name="epsSeconds"/>) AND its body is <paramref name="targetBody"/>. The transfer member
        /// (starts at the launch, far before the seam) and the launch / heliocentric members are all excluded
        /// by the seam gate; the body gate rejects any post-seam member that is not on the destination. Returns
        /// the selected committed indices in ascending committed-index order (a stable, contiguous set for the
        /// common single-chain case). Empty (=&gt; trigger OFF, byte-identical) when nothing qualifies or
        /// <paramref name="seamUT"/> / <paramref name="targetBody"/> is degenerate. Pure; no Unity.</para>
        /// </summary>
        internal static int[] SelectDescentMemberIndices(
            IReadOnlyList<MemberArrivalInfo> members, double seamUT, string targetBody, double epsSeconds)
        {
            if (members == null || members.Count == 0
                || double.IsNaN(seamUT) || double.IsInfinity(seamUT) || string.IsNullOrEmpty(targetBody))
                return System.Array.Empty<int>();

            var selected = new List<int>();
            for (int m = 0; m < members.Count; m++)
            {
                MemberArrivalInfo info = members[m];
                if (double.IsNaN(info.StartUT))
                    continue;
                if (info.StartUT >= seamUT - epsSeconds
                    && string.Equals(info.Body, targetBody, System.StringComparison.Ordinal))
                    selected.Add(info.CommittedIndex);
            }
            selected.Sort();
            return selected.ToArray();
        }

        /// <summary>The build-time engage/decline decision + derived set bounds (see <see cref="EvaluateEngage"/>).</summary>
        internal readonly struct DescentEngageDecision
        {
            internal DescentEngageDecision(bool engage, double setEndUT, double setMinStartUT,
                bool contiguous, bool startMatchesSeam, bool conicInRegion)
            {
                Engage = engage;
                SetEndUT = setEndUT;
                SetMinStartUT = setMinStartUT;
                Contiguous = contiguous;
                StartMatchesSeam = startMatchesSeam;
                ConicInRegion = conicInRegion;
            }

            /// <summary>True iff the descent trigger should engage (else the caller stays faithful/byte-identical).</summary>
            internal bool Engage { get; }
            /// <summary>The descent set's last member EndUT (=&gt; DescentEndUT); NaN if no windows.</summary>
            internal double SetEndUT { get; }
            /// <summary>The descent set's first member StartUT; NaN if no windows.</summary>
            internal double SetMinStartUT { get; }
            /// <summary>Every member has a window and the windows tile with no gap &gt; eps.</summary>
            internal bool Contiguous { get; }
            /// <summary>The first window begins at the seam (within eps).</summary>
            internal bool StartMatchesSeam { get; }
            /// <summary>conicEnd (= seam + captureShift) sits at/after the recorded SOI exit (or SOI-exit is NaN).</summary>
            internal bool ConicInRegion { get; }
        }

        /// <summary>
        /// PURE build-time decision: should the descent trigger ENGAGE for this re-aim looped arrival, and the
        /// derived set bounds (DescentEndUT, min start). It encodes the engage SAFETY GATES (review B1/m5) so they
        /// are unit-tested rather than living inline in the builder: the shared monotone descent head must be
        /// covered by SOME member at every UT in [seam, descentEnd] — every member has a window, the windows tile
        /// within <paramref name="seamEpsSeconds"/>, and the first begins at the seam — AND captureShift must be
        /// negative, the rotation period valid (&gt;0, finite), the seam valid, the set non-empty with end &gt; seam,
        /// and conicEnd (= seam + captureShift) at/after the recorded SOI exit (NaN SOI-exit skips that guard). Any
        /// failure =&gt; Engage false (faithful, byte-identical fallback) rather than engaging with a known blackout.
        /// <paramref name="sortedDescentWindows"/> MUST be ascending by StartUT (the caller sorts). Pure; no Unity.
        /// </summary>
        internal static DescentEngageDecision EvaluateEngage(
            bool foundDescentRun,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> sortedDescentWindows,
            int descentSetCount,
            double seamUT,
            double captureShiftSeconds,
            double rotationPeriod,
            double recordedSoiExitUT,
            double seamEpsSeconds)
        {
            double setEndUT = double.NaN;
            double setMinStartUT = double.NaN;
            // CONTIGUITY: require a window per member, the windows to tile (within eps), and (below) the first to
            // begin at the seam; otherwise the head would drop into no window mid-clip = a blank ghost.
            bool contiguous = sortedDescentWindows != null && sortedDescentWindows.Count == descentSetCount;
            if (sortedDescentWindows != null)
            {
                for (int k = 0; k < sortedDescentWindows.Count; k++)
                {
                    if (double.IsNaN(setEndUT) || sortedDescentWindows[k].EndUT > setEndUT)
                        setEndUT = sortedDescentWindows[k].EndUT;
                    if (double.IsNaN(setMinStartUT) || sortedDescentWindows[k].StartUT < setMinStartUT)
                        setMinStartUT = sortedDescentWindows[k].StartUT;
                    if (k > 0 && sortedDescentWindows[k].StartUT
                            > sortedDescentWindows[k - 1].EndUT + seamEpsSeconds)
                        contiguous = false;
                }
            }
            bool startMatchesSeam = !double.IsNaN(setMinStartUT)
                && System.Math.Abs(setMinStartUT - seamUT) <= seamEpsSeconds;
            // conicEnd must lie in the post-SOI-exit transfer region the entryUT derivation assumes (a very large
            // |captureShift| could push it before the SOI exit and desync the handoff).
            double conicEndRecorded = seamUT + captureShiftSeconds;
            bool conicInRegion = double.IsNaN(recordedSoiExitUT) || conicEndRecorded >= recordedSoiExitUT;
            bool engage = foundDescentRun
                && !double.IsNaN(captureShiftSeconds) && captureShiftSeconds < 0.0
                && rotationPeriod > 0.0 && !double.IsInfinity(rotationPeriod)
                && !double.IsNaN(seamUT)
                && descentSetCount > 0
                && !double.IsNaN(setEndUT) && setEndUT > seamUT
                && contiguous && startMatchesSeam && conicInRegion;
            return new DescentEngageDecision(
                engage, setEndUT, setMinStartUT, contiguous, startMatchesSeam, conicInRegion);
        }

        /// <summary>The direct-path decision of the descent trigger (see <see cref="DecideDirectPathTrigger"/>).</summary>
        internal enum DirectPathTriggerFence
        {
            /// <summary>A heliocentric parking departure: the resolver shifts the capture conics, so the
            /// trigger keeps the geometric shift (unchanged behaviour).</summary>
            ParkingPath,
            /// <summary>A direct transfer whose trigger does not engage: nothing changes (the unit keeps
            /// today's capture shift and stays without a trigger).</summary>
            NotEngaged,
            /// <summary>A direct transfer whose arrival hold aligns the arrival and fits the cadence: the
            /// trigger is left off (applied shift 0) and the descent or docking approach plays after the
            /// arrival on the held clock.</summary>
            LeaveForHold,
            /// <summary>A direct transfer with no hold that aligns this arrival (none, a moon hold on
            /// a flight that lands on the planet too, an orbit-only arrival): the trigger stays engaged on the geometric
            /// shift (today's early play, at the recorded site).</summary>
            KeepNoHold,
            /// <summary>A direct transfer whose hold could be clamped by the cadence: the trigger stays
            /// engaged on the geometric shift (today's early play, at the recorded site).</summary>
            KeepNoRoom,
        }

        /// <summary>True when the unit keeps today's capture shift (the geometric one): every fence
        /// but <see cref="DirectPathTriggerFence.LeaveForHold"/>. A trigger that did not engage keeps
        /// it too, so its unit, its log line and its render manifest stay as they were (re-deciding
        /// it with shift 0 could engage a trigger today's unit never had).</summary>
        internal static bool KeepsGeometricShift(DirectPathTriggerFence fence)
            => fence != DirectPathTriggerFence.LeaveForHold;

        /// <summary>The log name of an arrival hold's kind: none, rotation, station, joint or config.</summary>
        internal static string DescribeArrivalHoldKind(in ArrivalHoldPlanner.ArrivalHoldResult hold)
        {
            if (!hold.Applied)
                return "none";
            if (hold.IsConfigHold)
                return "config";
            if (hold.IsJointHold)
                return "joint";
            return hold.IsStationHold ? "station" : "rotation";
        }

        /// <summary>
        /// PURE direct-path fence of the descent trigger (W1 landings PR A; owner rulings for the plan:
        /// a looped landing never touches down off its recorded spot, and the early trigger is dropped
        /// only where the arrival hold exists and fits). The resolver applies no capture shift on the
        /// direct path (<see cref="ReaimSegmentAssembler.DepartsFromLaunchBodyCenter"/>), so a trigger
        /// engaged on the build-time geometric shift (Hohmann time minus the recorded time) times its
        /// descent off a conic end that is not where the drawn parking conic ends: the descent or the
        /// docking approach plays before the ship gets there. Leaving the trigger lets the unit's arrival
        /// hold time the arrival instead, which lands a landing on its recorded site (rotation hold) and
        /// a dock at the recorded station phase (station hold), but only when:
        /// <list type="bullet">
        /// <item>the hold is applied and is the single-period kind this arrival needs: a rotation hold
        ///   for a landing (<paramref name="arrivalIsLanding"/>), a station hold for a station dock
        ///   (<paramref name="arrivalIsStationDock"/>), also with a landing after it, whether the
        ///   hold suits that landing too (a joint hold) or not: the early trigger knows no dock and would
        ///   play the landing, and deliver, before it. A moon hold times a flight that stops in orbit on
        ///   its way to a moon, which has no part over the planet's ground; with such a part it accepts a
        ///   rotation error by design, and an orbit-only arrival has no hold, so those keep today
        ///   (<see cref="DirectPathTriggerFence.KeepNoHold"/>). A dock whose destination parking run is
        ///   2+ revolutions has its loiter cut, and the plain hold refuses a cut after the arrival
        ///   (<see cref="ArrivalHoldPlanner.ComputeArrivalHold"/>), so it has no station hold and keeps
        ///   today too;</item>
        /// <item>the hold has room: <c>compressedSpan + T_align + T_launch &lt;= cadence</c>, the worst
        ///   per-loop hold (just under one align period) plus the launch hold's borrow (just under one
        ///   launch-body day, when engaged) inside the cadence, so the span clock never clamps the hold
        ///   (<c>GhostPlaybackLogic.SpanClock</c>: <c>compressedSpan + hold &gt; cycleDuration</c>
        ///   cuts it). Otherwise <see cref="DirectPathTriggerFence.KeepNoRoom"/>.</item>
        /// </list>
        /// A parking departure returns <see cref="DirectPathTriggerFence.ParkingPath"/> and a direct
        /// unit whose trigger would not engage returns <see cref="DirectPathTriggerFence.NotEngaged"/>.
        /// Pure; no Unity.
        /// </summary>
        internal static DirectPathTriggerFence DecideDirectPathTrigger(
            bool departsFromLaunchBodyCenter,
            bool engagesOnGeometricShift,
            in ArrivalHoldPlanner.ArrivalHoldResult hold,
            bool arrivalIsLanding,
            bool arrivalIsStationDock,
            double compressedSpanSeconds,
            double launchHoldPeriodSeconds,
            double cadenceSeconds,
            bool holdNeedsRoom = true)
        {
            if (!departsFromLaunchBodyCenter)
                return DirectPathTriggerFence.ParkingPath;
            if (!engagesOnGeometricShift)
                return DirectPathTriggerFence.NotEngaged;

            double tAlign = hold.AlignPeriodSeconds;
            // A flight on to a moon has nothing over the planet's ground to time by the planet's day.
            bool goesOnToAMoon = hold.Applied && hold.ConfigMoonCount > 0 && !arrivalIsLanding && !arrivalIsStationDock;
            bool alignsThisArrival = hold.Applied && !hold.IsConfigHold && (!hold.IsJointHold || arrivalIsStationDock)
                && hold.HoldSeconds > 0.0 && !double.IsInfinity(hold.HoldSeconds)
                && !double.IsNaN(tAlign) && !double.IsInfinity(tAlign) && tAlign > 0.0
                && ((arrivalIsLanding && !hold.IsStationHold)
                    || (arrivalIsStationDock && hold.IsStationHold));
            if (!alignsThisArrival && !goesOnToAMoon)
                return DirectPathTriggerFence.KeepNoHold;

            // A landing whose every launch turns its way in to the ground (LandingAim) never waits.
            if (!holdNeedsRoom)
                return DirectPathTriggerFence.LeaveForHold;

            double tLaunch = double.IsNaN(launchHoldPeriodSeconds) || double.IsInfinity(launchHoldPeriodSeconds)
                || launchHoldPeriodSeconds <= 0.0
                ? 0.0 : launchHoldPeriodSeconds;
            if (double.IsNaN(compressedSpanSeconds) || double.IsNaN(cadenceSeconds)
                || double.IsInfinity(cadenceSeconds) || cadenceSeconds <= 0.0
                || compressedSpanSeconds + tAlign + tLaunch > cadenceSeconds)
                return DirectPathTriggerFence.KeepNoRoom;

            return DirectPathTriggerFence.LeaveForHold;
        }

        /// <summary>
        /// PURE per-member resolution for a descent-set member under the multi-member shared trigger: computes
        /// the shared descent head via <see cref="ComputeDescentMemberHead"/> (member-agnostic) and dispatches
        /// it to THIS member by window. A descent member renders ONLY during the <see cref="DescentHeadPhase.Descent"/>
        /// phase AND only the slice of the (single, monotone) descent clip whose head falls inside its own
        /// <c>[memberStartUT, memberEndUT]</c> window — so the chain members #N, #N+1, … each carry their own
        /// contiguous portion of the clip, exactly as they play un-looped, with no tearing at the seams.
        ///
        /// <para>In every other phase (Inert before the icon reaches the deorbit point, Loiter while the icon
        /// circles the transfer member's conic, Done after the clip ends) the descent member is HIDDEN — it
        /// NEVER renders on the raw loop clock (that is the wrong-rotation bug). Returns true (with
        /// <paramref name="head"/> set) when this member should render at the re-anchored head; false (head NaN)
        /// to hide it this frame. Pure; no Unity.</para>
        /// </summary>
        internal static bool TryResolveDescentMemberHead(
            double currentUT,
            long cycleIndex,
            double phaseAnchorUT,
            double cadenceSeconds,
            double spanStartUT,
            double recordedDeorbitUT,
            double descentEndUT,
            double rotationPeriod,
            double parkingPeriod,
            double captureShiftSeconds,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            double memberStartUT,
            double memberEndUT,
            out double head,
            out DescentHeadPhase phase,
            double siteAlignOffsetSeconds = 0.0)
        {
            phase = ComputeDescentMemberHead(
                currentUT, cycleIndex, phaseAnchorUT, cadenceSeconds, spanStartUT,
                recordedDeorbitUT, descentEndUT, rotationPeriod, parkingPeriod, captureShiftSeconds,
                loiterCuts, out double sharedHead, siteAlignOffsetSeconds);

            // Doubly-inclusive epsilon window, matching the normal-path IsLoopUTInMemberWindow contract. At an
            // exact-abutting or slightly-overlapping chain seam (real recordings can overlap ~0.02 s) the head can
            // momentarily satisfy two adjacent members at once, rendering both for one frame. That is accepted:
            // the members are a continuous chain so both draw the SAME world position (same head UT, abutting
            // recordings), so it reads as one ghost, not two; a clean per-member tiling would need each member to
            // know its neighbours' windows, which this per-member seam deliberately does not. The builder declines
            // to engage on a REAL gap (review B1), so the only residual is this harmless same-position seam frame.
            if (phase == DescentHeadPhase.Descent
                && sharedHead >= memberStartUT - LoopTiming.BoundaryEpsilon
                && sharedHead <= memberEndUT + LoopTiming.BoundaryEpsilon)
            {
                head = sharedHead;
                return true;
            }

            head = double.NaN;
            return false;
        }
    }

    /// <summary>
    /// Always-on, bounded descent-render lifecycle logger - the decision-side complement to the truth-side
    /// <c>MapRenderProbe</c>. A descent member is hidden (never created as a ghost) until its short render
    /// window, which at high time-warp is skipped between frames, so the probe never observes it; this trace
    /// states per loop cycle whether the descent RENDERED (a frame landed in its window), was SKIPPED (warp
    /// stepped over it), and what the window bounds were - the evidence needed to diagnose "it didn't descend"
    /// from the log alone. Holds the per-unit <see cref="DescentTrigger.DescentTraceState"/>; the decision is the
    /// pure <see cref="DescentTrigger.ClassifyDescentRenderEvent"/>. One bounded set of lines per cycle, so it is
    /// Info/Warn (not gated behind mapRenderTracing).
    /// </summary>
    internal static class DescentRenderTrace
    {
        private static readonly Dictionary<string, DescentTrigger.DescentTraceState> stateByUnit =
            new Dictionary<string, DescentTrigger.DescentTraceState>(StringComparer.Ordinal);

        internal static void ResetForTesting() => stateByUnit.Clear();

        /// <summary>
        /// Called per descent-member per frame from the resolver. Emits at most one bounded line per cycle event
        /// (WindowOpened / Rendered / Skipped); idempotent across the multiple per-frame resolver call sites.
        /// </summary>
        internal static void Note(
            string unitKey, int member, long cycle, DescentTrigger.DescentHeadPhase phase,
            double currentUT, double entryUT, double triggerUT, double recordedDeorbitUT, double descentEndUT,
            double cadenceSeconds, double rotationPeriod, double captureShiftSeconds = double.NaN,
            double siteAlignOffsetSeconds = 0.0, double windowOffsetSeconds = double.NaN)
        {
            if (string.IsNullOrEmpty(unitKey))
                return;
            stateByUnit.TryGetValue(unitKey, out DescentTrigger.DescentTraceState s);
            // Capture the previous distinct frame's UT BEFORE classifying (the multiple per-frame resolver call
            // sites share one currentUT, so only the first updates LastUT; the rest see prevUT == currentUT).
            double prevUT = s.LastUT;
            bool havePrev = s.HaveLastUT && prevUT != currentUT;
            DescentTrigger.DescentRenderEvent ev = DescentTrigger.ClassifyDescentRenderEvent(ref s, cycle, phase);
            if (!s.HaveLastUT || currentUT != s.LastUT)
            {
                s.LastUT = currentUT;
                s.HaveLastUT = true;
            }
            stateByUnit[unitKey] = s;
            if (ev == DescentTrigger.DescentRenderEvent.None)
                return;
            double frameStep = havePrev ? currentUT - prevUT : double.NaN;

            var ic = CultureInfo.InvariantCulture;
            double clip = descentEndUT - recordedDeorbitUT;       // descent clip live duration
            double winEnd = triggerUT + clip;                     // render window [trigger, trigger+clip]
            double pctOfLoop = cadenceSeconds > 0.0 ? 100.0 * clip / cadenceSeconds : double.NaN;
            // Rotation-alignment residual: the descent lands on the EXACT recorded site iff (trigger - deorbit)
            // is a whole number of destination rotations plus the window's S4 site-align offset. By construction
            // this is ~0; a non-zero value would mean a wrong landing site (a broken trigger), so logging it
            // makes "correct site" provable from the log.
            double rotResidualDeg = DescentTrigger.SiteRotationResidualDeg(
                triggerUT, recordedDeorbitUT, rotationPeriod, siteAlignOffsetSeconds);
            // M-A7 render-composition CLOCK-EVENT capture (capture point 4, descent half): this
            // classification is already exactly-once-per-cycle-event, and rotResidualDeg is exactly
            // RC-DESCENT's trigger-congruence measurement. One guarded call; instant no-op when the
            // manifest env gate is unarmed.
            //
            // The resolved head is NOT passed down to this trace by the resolver, so it is recomputed
            // HERE from the three values the trace already holds, through the SAME pure helper the
            // resolver's Descent branch uses (DescentTrigger.ComputeDescentEffectiveHeadUT ==
            // recordedDeorbitUT + (currentUT - triggerUT), NaN before the trigger). That is a
            // re-evaluation of one pure expression on identical inputs, not a second derivation.
            // Only the DESCENT phase actually has a head - in Inert/Loiter the member is hidden and in
            // Done the clip has ended, so those events carry no detailD at all rather than a
            // plausible-looking extrapolation past the end of the clip.
            double headUT = phase == DescentTrigger.DescentHeadPhase.Descent
                ? DescentTrigger.ComputeDescentEffectiveHeadUT(currentUT, triggerUT, recordedDeorbitUT)
                : double.NaN;
            // captureShiftSeconds = the capture shift THIS window's trigger and entry were timed off
            // (GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds): on a parking-path unit it is
            // the window's applied shift, not the plan unit's build value, so the verifier's leg-2
            // recompute reads it from the event (detailE) instead of from the plan.
            // siteAlignOffsetSeconds rides the same way (detailF): it is the window's resolver answer,
            // which the plan does not carry. So does windowOffsetSeconds (detailG), what this window's
            // launch adds to the even step; NaN, and no key, on a unit that launches on even steps.
            Parsek.MapRender.RenderCompositionRecorder.NoteDescentPhaseEvent(
                member, cycle, currentUT, phase.ToString(), triggerUT, entryUT, rotResidualDeg, headUT,
                captureShiftSeconds, siteAlignOffsetSeconds, windowOffsetSeconds);
            switch (ev)
            {
                case DescentTrigger.DescentRenderEvent.WindowOpened:
                    ParsekLog.Info("ReaimDescent",
                        $"DESCENT WINDOW cycle={cycle.ToString(ic)}: loitering now; descent renders at " +
                        $"[{triggerUT.ToString("R", ic)},{winEnd.ToString("R", ic)}] " +
                        $"(clip={clip.ToString("F0", ic)}s = {pctOfLoop.ToString("F4", ic)}% of the " +
                        $"{cadenceSeconds.ToString("F0", ic)}s loop; entry={entryUT.ToString("R", ic)}; " +
                        $"siteAlignOffset={siteAlignOffsetSeconds.ToString("F1", ic)}s " +
                        $"siteRotResidual={rotResidualDeg.ToString("F4", ic)}deg = lands on the recorded site)");
                    break;
                case DescentTrigger.DescentRenderEvent.Rendered:
                    ParsekLog.Info("ReaimDescent",
                        $"DESCENT RENDERED cycle={cycle.ToString(ic)} member={member.ToString(ic)}: a frame landed in " +
                        $"the window at liveUT={currentUT.ToString("R", ic)} (trigger={triggerUT.ToString("R", ic)}); the " +
                        "ghost is created this frame - see the [MapRenderProbe]/[MapRenderTrace] truth lines for its world position.");
                    break;
                case DescentTrigger.DescentRenderEvent.Reverted:
                    // frameStep = currentUT - the previous frame this trace saw. The descent had already rendered
                    // this cycle (a Rendered line preceded this) but the head fell back to phase=Loiter/Inert
                    // before reaching Done - the icon left the descent clip and re-circled the loiter conic. A
                    // SMALL frameStep means the revert happened across an ordinary frame (a genuine mid-clip
                    // cancel - the bug), while a LARGE frameStep means warp jumped the head back out of the
                    // window. The descent member's map vessel is kept hidden right after this; grep [GhostMap]
                    // for 'Loop member map vessel kept hidden' with 'mission-loop-out-of-window' near this liveUT.
                    ParsekLog.Warn("ReaimDescent",
                        $"DESCENT REVERTED cycle={cycle.ToString(ic)} member={member.ToString(ic)}: phase={phase} " +
                        $"after the descent had RENDERED this cycle - the icon left the descent clip and fell back to the " +
                        $"loiter conic at liveUT={currentUT.ToString("R", ic)} " +
                        $"(window=[{triggerUT.ToString("R", ic)},{winEnd.ToString("R", ic)}] clip={clip.ToString("F0", ic)}s). " +
                        $"prevFrameUT={(havePrev ? prevUT.ToString("R", ic) : "n/a")} frameStep={(double.IsNaN(frameStep) ? "n/a" : frameStep.ToString("F0", ic) + "s")} " +
                        $"cause={(!double.IsNaN(frameStep) && frameStep > clip ? "warp-jumped-head-out-of-window" : "mid-clip-cancel (head fell back across an ordinary frame - the descent/loiter render bug)")}. " +
                        "The descent member's map vessel is kept hidden from here; see the matching [GhostMap] 'Loop member map vessel kept hidden' line (reason=mission-loop-out-of-window).");
                    break;
                case DescentTrigger.DescentRenderEvent.Skipped:
                    // frameStep = currentUT - the previous frame this trace saw. If frameStep > the clip, the
                    // frame literally stepped over the window (warp / a stutter); if frameStep is SMALL yet no
                    // Descent frame fired, the resolver was not called inside the window (the view was not
                    // rendering it) - two very different causes, now distinguishable from the log.
                    bool steppedOver = !double.IsNaN(frameStep) && frameStep > clip;
                    ParsekLog.Warn("ReaimDescent",
                        $"DESCENT SKIPPED cycle={cycle.ToString(ic)}: reached Done at liveUT={currentUT.ToString("R", ic)} with NO " +
                        $"frame inside the descent window [{triggerUT.ToString("R", ic)},{winEnd.ToString("R", ic)}] " +
                        $"(clip={clip.ToString("F0", ic)}s = {pctOfLoop.ToString("F4", ic)}% of the loop). " +
                        $"prevFrameUT={(havePrev ? prevUT.ToString("R", ic) : "n/a")} frameStep={(double.IsNaN(frameStep) ? "n/a" : frameStep.ToString("F0", ic) + "s")} " +
                        $"cause={(steppedOver ? "frame-stepped-over-window (drop warp inside it)" : "resolver-not-called-in-window (view not rendering the descent there)")}.");
                    break;
            }
        }
    }
}
