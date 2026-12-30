using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Synthesized motion (gimbals, control surfaces, sun tracking, converters, EVA jetpack).
    internal static partial class GhostPlaybackLogic
    {
        #region S3 — synthesized motion (gimbal, control surfaces, sun tracking)

        /// <summary>
        /// The longest UT gap a synthesis derivative will differentiate across. A longer gap is
        /// not clamped - it is DISCARDED and the sample re-seeded. Clamping a derivative's
        /// denominator inflates the answer instead of bounding it, which under time warp reads as
        /// a violent manoeuvre and pins every synthesized surface at its clamp.
        /// </summary>
        internal const double MaxSynthSampleSeconds = 1.0;

        /// <summary>EMA weight on the newest angular-velocity sample. Low = smooth, laggy.</summary>
        internal const float SynthAngularEmaAlpha = 0.25f;
        /// <summary>Angular rates below this are noise, not manoeuvring; everything decays to neutral.</summary>
        internal const float SynthAngularDeadbandDegPerSec = 0.5f;
        /// <summary>Degrees of gimbal per deg/s of body rate. A 5 deg/s pitch buys a 5 deg gimbal.</summary>
        internal const float GimbalGainDegPerDegPerSec = 1.0f;
        /// <summary>Degrees of control-surface deflection per deg/s of body rate.</summary>
        internal const float ControlSurfaceGainDegPerDegPerSec = 2.0f;
        /// <summary>Fallback surface range when the module carries no readable authority.</summary>
        internal const float DefaultControlSurfaceRangeDegrees = 15f;
        internal const float DefaultGimbalRangeDegrees = 4f;
        /// <summary>How fast a synthesized deflection is allowed to move toward its target.</summary>
        internal const float SynthDeflectionSlewDegPerSec = 90f;
        /// <summary>Stock tracking panels slew slowly; this is the visual cap, deg/s.</summary>
        internal const float SunTrackingSlewDegPerSec = 20f;

        /// <summary>
        /// The ghost's body-frame angular velocity in deg/s, from two APPLIED world rotations.
        ///
        /// Every quaternion operation here is written out by hand. <c>Quaternion.Inverse</c>,
        /// <c>operator*</c> and <c>ToAngleAxis</c> are all Unity native calls that throw outside a
        /// Unity runtime, and this decision has to be provable in a headless xUnit process. The
        /// struct itself is safe — only its static math is native.
        ///
        /// The inputs are APPLIED WORLD ROTATIONS, read off the ghost transform after positioning.
        /// They are never <c>TrajectoryPoint.rotation</c> values pulled from a flat Points list: in
        /// a RELATIVE track section that field holds an ANCHOR-LOCAL rotation rather than
        /// srfRelRotation, so differencing two of them across a section boundary mixes frames and
        /// invents a rotation that never happened.
        /// </summary>
        internal static Vector3 ComputeLocalAngularVelocityDegPerSec(
            Quaternion previous, Quaternion current, double deltaSeconds)
        {
            if (deltaSeconds <= 0.0 || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
                return Vector3.zero;

            // delta = conjugate(previous) * current, i.e. the rotation applied in previous's frame.
            float px = -previous.x, py = -previous.y, pz = -previous.z, pw = previous.w;
            float dx = pw * current.x + px * current.w + py * current.z - pz * current.y;
            float dy = pw * current.y - px * current.z + py * current.w + pz * current.x;
            float dz = pw * current.z + px * current.y - py * current.x + pz * current.w;
            float dw = pw * current.w - px * current.x - py * current.y - pz * current.z;

            // Shortest arc: q and -q are the same rotation, and only one of them has a small angle.
            if (dw < 0f) { dx = -dx; dy = -dy; dz = -dz; dw = -dw; }

            double sinHalf = Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
            if (sinHalf <= 1e-7)
                return Vector3.zero;
            if (dw > 1f) dw = 1f;

            double angleDeg = 2.0 * Math.Atan2(sinHalf, dw) * (180.0 / Math.PI);
            double scale = angleDeg / deltaSeconds / sinHalf;
            if (double.IsNaN(scale) || double.IsInfinity(scale))
                return Vector3.zero;

            return new Vector3((float)(dx * scale), (float)(dy * scale), (float)(dz * scale));
        }

        /// <summary>
        /// One gap-frame decay of a smoothed scalar rate toward zero, weighted exactly as an EMA
        /// against a zero sample would be. Used where a frame carries no differentiable sample (a
        /// warp gap) but holding the last rate would freeze a visual: decaying answers "we no longer
        /// know that this is still happening" instead of "it is still happening". Snaps to exactly 0
        /// once the residue is below a ten-thousandth of a degree per second so the value settles
        /// rather than asymptoting forever.
        /// </summary>
        internal static float DecayRateTowardZero(float rate, float alpha)
        {
            if (float.IsNaN(rate) || float.IsInfinity(rate)) return 0f;
            if (float.IsNaN(alpha) || alpha <= 0f) return rate;
            if (alpha >= 1f) return 0f;

            float decayed = rate * (1f - alpha);
            return Math.Abs(decayed) < 1e-4f ? 0f : decayed;
        }

        /// <summary>Exponential moving average of a vector. Pure; <c>Vector3.Lerp</c> is managed but this is explicit.</summary>
        internal static Vector3 ComputeEmaVector(Vector3 previous, Vector3 sample, float alpha)
        {
            if (float.IsNaN(alpha) || alpha <= 0f) return previous;
            if (alpha >= 1f) return sample;
            float keep = 1f - alpha;
            return new Vector3(
                previous.x * keep + sample.x * alpha,
                previous.y * keep + sample.y * alpha,
                previous.z * keep + sample.z * alpha);
        }

        /// <summary>
        /// Maps a body rate (deg/s) to a control deflection (deg): opposite sign (a control surface
        /// or gimbal that produces a nose-up rate is itself deflected the other way), gain-scaled,
        /// deadbanded, and hard-clamped to the module's own authority. Rates below the deadband
        /// answer exactly 0 so the surface settles instead of shimmering on sampling noise.
        /// </summary>
        internal static float ComputeSynthDeflectionDegrees(
            float bodyRateDegPerSec, float gain, float rangeDegrees)
        {
            if (float.IsNaN(bodyRateDegPerSec) || float.IsInfinity(bodyRateDegPerSec))
                return 0f;
            if (Math.Abs(bodyRateDegPerSec) < SynthAngularDeadbandDegPerSec)
                return 0f;

            float range = float.IsNaN(rangeDegrees) || rangeDegrees <= 0f
                ? DefaultControlSurfaceRangeDegrees
                : rangeDegrees;
            float raw = -bodyRateDegPerSec * gain;
            return Math.Min(Math.Max(raw, -range), range);
        }

        /// <summary>
        /// Rate-limited move of a synthesized angle toward its target. Pure. Without this a
        /// deflection would jump the full clamp width on the first frame a manoeuvre starts, and a
        /// derivative spike at a trajectory sample boundary would show up as a visible twitch.
        /// </summary>
        internal static float SlewTowardDegrees(
            float currentDegrees, float targetDegrees, float maxRateDegPerSec, double deltaSeconds)
        {
            if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds <= 0.0)
                return currentDegrees;
            if (float.IsNaN(targetDegrees) || float.IsInfinity(targetDegrees))
                return currentDegrees;

            float maxStep = (float)(maxRateDegPerSec * Math.Min(deltaSeconds, 1.0));
            float delta = targetDegrees - currentDegrees;
            if (Math.Abs(delta) <= maxStep)
                return targetDegrees;
            return currentDegrees + (delta > 0f ? maxStep : -maxStep);
        }

        /// <summary>
        /// Signed rate of change of a ground-track heading, degrees per second, measured about the
        /// local up. Pure: <c>Vector3.Dot</c> / <c>Vector3.Cross</c> and the struct's own magnitude
        /// are managed C#, not native calls.
        /// </summary>
        internal static float ComputeHeadingRateDegPerSec(
            Vector3 previousHeading, Vector3 currentHeading, Vector3 up, double deltaSeconds)
        {
            if (deltaSeconds <= 0.0 || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
                return 0f;
            if (previousHeading.sqrMagnitude <= 1e-8f || currentHeading.sqrMagnitude <= 1e-8f
                || up.sqrMagnitude <= 1e-8f)
            {
                return 0f;
            }

            Vector3 axis = up.normalized;
            Vector3 a = (previousHeading - axis * Vector3.Dot(previousHeading, axis)).normalized;
            Vector3 b = (currentHeading - axis * Vector3.Dot(currentHeading, axis)).normalized;
            if (a.sqrMagnitude <= 1e-8f || b.sqrMagnitude <= 1e-8f)
                return 0f;

            double cos = Math.Min(Math.Max(Vector3.Dot(a, b), -1f), 1f);
            double sin = Vector3.Dot(Vector3.Cross(a, b), axis);
            double angleDeg = Math.Atan2(sin, cos) * (180.0 / Math.PI);
            return (float)(angleDeg / deltaSeconds);
        }

        /// <summary>
        /// The angle (degrees, about <paramref name="axis"/>) that would point
        /// <paramref name="referenceForward"/> at <paramref name="towardTarget"/>, both projected
        /// onto the plane perpendicular to the axis. Returns false when either projection collapses
        /// (target along the axis, or an unusable axis) — the caller HOLDS its current angle rather
        /// than snapping to an arbitrary one. Pure.
        /// </summary>
        internal static bool TryComputeAimAngleDegrees(
            Vector3 towardTarget, Vector3 axis, Vector3 referenceForward, out float angleDegrees)
            => TryComputeAimAngleDegrees(
                towardTarget, axis, referenceForward, out angleDegrees, out _, out _);

        /// <summary>
        /// The diagnosing overload. <paramref name="targetPerpendicular"/> and
        /// <paramref name="referencePerpendicular"/> are the two projections into the aim plane, and
        /// they are what tells a "the Sun is along the axis" hold (target ~ 0, legitimate) apart
        /// from a frame bug (reference ~ 0). The H36 flight had no way to distinguish them and the
        /// cell's failure message could only list both possibilities.
        /// </summary>
        internal static bool TryComputeAimAngleDegrees(
            Vector3 towardTarget, Vector3 axis, Vector3 referenceForward,
            out float angleDegrees, out float targetPerpendicular, out float referencePerpendicular)
        {
            angleDegrees = 0f;
            targetPerpendicular = 0f;
            referencePerpendicular = 0f;
            if (towardTarget.sqrMagnitude <= 1e-8f || axis.sqrMagnitude <= 1e-8f
                || referenceForward.sqrMagnitude <= 1e-8f)
            {
                return false;
            }

            Vector3 n = axis.normalized;
            Vector3 target = towardTarget - n * Vector3.Dot(towardTarget, n);
            Vector3 reference = referenceForward - n * Vector3.Dot(referenceForward, n);
            targetPerpendicular = target.magnitude;
            referencePerpendicular = reference.magnitude;
            if (target.sqrMagnitude <= 1e-8f || reference.sqrMagnitude <= 1e-8f)
                return false;

            target = target.normalized;
            reference = reference.normalized;
            double cos = Math.Min(Math.Max(Vector3.Dot(reference, target), -1f), 1f);
            double sin = Vector3.Dot(Vector3.Cross(reference, target), n);
            angleDegrees = (float)(Math.Atan2(sin, cos) * (180.0 / Math.PI));
            return true;
        }

        /// <summary>Where a surface stands with no deflection: a flap where its pose last put it.</summary>
        internal static Quaternion ControlSurfaceRest(ControlSurfaceGhostInfo c, int index)
            => c.flap == null || double.IsNaN(c.flap.writtenValue)
                ? c.neutralRotations[index] : ModPoseRotation(c.flap, c.flap.writtenValue);

        /// <summary>
        /// Restores every synthesized transform to the neutral pose captured at build time. Called
        /// on a loop cycle (step 3g) — <see cref="ResetForLoopCycle"/> can zero the numbers but not
        /// touch a Transform, and a pivot left aimed at last orbit's Sun is the M4 bug class.
        /// </summary>
        internal static int RestoreSynthesizedMotionNeutralPoses(GhostPlaybackState state)
        {
            SynthesizedMotionGhostInfos synth = state?.synthesizedMotionInfos;
            if (synth == null) return 0;

            int restored = 0;

            if (synth.gimbals != null)
            {
                for (int i = 0; i < synth.gimbals.Count; i++)
                {
                    GimbalGhostInfo g = synth.gimbals[i];
                    if (g?.gimbalTransforms == null) continue;
                    g.currentDeflection = Vector2.zero;
                    for (int t = 0; t < g.gimbalTransforms.Count && t < g.neutralRotations.Count; t++)
                    {
                        if (g.gimbalTransforms[t] == null) continue;
                        g.gimbalTransforms[t].localRotation = g.neutralRotations[t];
                        restored++;
                    }
                    ReaimGimbalLookAtConstraints(g);
                }
            }

            if (synth.controlSurfaces != null)
            {
                for (int i = 0; i < synth.controlSurfaces.Count; i++)
                {
                    ControlSurfaceGhostInfo c = synth.controlSurfaces[i];
                    if (c?.surfaceTransforms == null) continue;
                    c.currentDeflection = 0f;
                    for (int t = 0; t < c.surfaceTransforms.Count && t < c.neutralRotations.Count; t++)
                    {
                        if (c.surfaceTransforms[t] == null) continue;
                        c.surfaceTransforms[t].localRotation = ControlSurfaceRest(c, t);
                        restored++;
                    }
                }
            }

            if (synth.sunTrackers != null)
            {
                for (int i = 0; i < synth.sunTrackers.Count; i++)
                {
                    SunTrackingGhostInfo s = synth.sunTrackers[i];
                    if (s?.pivotTransform == null) continue;
                    s.currentAngleDegrees = 0f;
                    s.hasAimed = false;
                    s.pivotTransform.localRotation = s.neutralRotation;
                    RestoreSunPitch(s.pitch);
                    restored++;
                }
            }

            // S7: STOP every running loop and put its transforms back to phase 0. Without the stop,
            // a drill switched on during the prior cycle would keep turning through the start of
            // the next one - before the recording's own ConverterActivated has replayed - so the
            // second cycle of a looping mining replay would show the drill already running.
            if (synth.converterLoops != null)
            {
                for (int i = 0; i < synth.converterLoops.Count; i++)
                {
                    ConverterLoopGhostInfo loop = synth.converterLoops[i];
                    if (loop == null) continue;
                    loop.active = false;
                    loop.activeSinceUT = 0.0;
                    if (loop.colorClip != null && loop.colorClip.writtenPosition != 0.0)
                    {
                        WriteModClip(loop.colorClip, 0.0);
                        restored++;
                    }
                    if (loop.transforms == null) continue;
                    for (int t = 0; t < loop.transforms.Count; t++)
                    {
                        ConverterLoopTransformState ts = loop.transforms[t];
                        if (ts?.t == null || ts.phases == null || ts.phases.Length == 0) continue;
                        WriteLoopPose(ts, 0, 0, 0f);
                        restored++;
                    }
                }
            }

            restored += RestoreConverterClips(synth);
            restored += RestoreModSpins(synth);
            ForgetSpawnModLamps(state);
            restored += RestoreModClips(synth);
            restored += RestoreModPoses(state, synth);

            if (restored > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "loop-synth-restore",
                    $"Loop cycle: restored {restored} synthesized transform(s) to neutral " +
                    $"(vessel='{state.vesselName ?? "unknown"}')", 1.0);
            return restored;
        }

        /// <summary>
        /// The single S3 per-frame entry, called from <c>ApplyFrameVisuals</c> beside
        /// <c>UpdateActiveRobotics</c>. Everything below the first two guards is gated: a ghost with
        /// no gimbal, no control surface and no tracking pivot pays one null check and one
        /// <c>IsEmpty</c> check per frame.
        /// </summary>
        internal static void UpdateSynthesizedMotion(GhostPlaybackState state, double currentUT)
        {
            if (state?.ghost == null) return;
            SynthesizedMotionGhostInfos synth = state.synthesizedMotionInfos;
            if (synth == null || synth.IsEmpty) return;

            // S7 runs FIRST and OUTSIDE the delta-time machinery below, deliberately. The other
            // three families are attitude-DERIVATIVE driven, so they need a usable dt and re-seed
            // (skipping the frame) when they cannot get one. A running loop needs no derivative at
            // all: its phase is a pure function of (currentUT - activeSinceUT). Putting it after
            // the re-seed guard would freeze every drill in the scene for the whole of a sustained
            // time warp — precisely the situation a mining base is usually watched in.
            DriveConverterLoops(state, synth, currentUT);
            DriveConverterClips(state, synth, currentUT);
            // The same shape: a pure function of the UT.
            DriveModSpins(state, synth, currentUT);
            DriveModClips(state, synth, currentUT);
            DriveModPoses(state, synth, currentUT);

            // The APPLIED world rotation — post-positioning, post-frame-resolution, correct on
            // Absolute and RELATIVE sections alike because it is the transform, not stored data.
            Quaternion currentRotation = state.ghost.transform.rotation;

            if (double.IsNaN(state.prevSynthUT) || double.IsInfinity(state.prevSynthUT))
            {
                state.prevSynthRotation = currentRotation;
                state.prevSynthUT = currentUT;
                return;
            }

            double deltaSeconds = currentUT - state.prevSynthUT;
            if (deltaSeconds <= 0.0 || deltaSeconds > MaxSynthSampleSeconds)
            {
                // Paused, same-frame double call, a backwards scrub, or a gap too long to
                // differentiate across (high warp, a hitch, a stall). RE-SEED AND SKIP THE SAMPLE
                // rather than clamping the denominator: dividing a full-interval angle by a capped
                // dt does not GUARD the rate, it INFLATES it - a 10 s gap over-reports by 10x, so
                // a slowly-coasting ghost under warp would sit pinned at full deflection while its
                // true rate is under the deadband. A negative dt would invert the sign outright.
                //
                // Accepted: under SUSTAINED warp every frame re-seeds here, so a gimbal or surface
                // holds its last deflection instead of easing to neutral. Left as-is deliberately —
                // the hold is bounded by the clamp, invisible at warp's own visual scale, and
                // self-correcting on the first sub-second frame. Wheel steering does NOT get the same
                // pass (see ResolveGhostHeadingRateDegPerSec): its held state is a caliper angle a
                // player reads directly off a parked rover, so that one decays.
                state.prevSynthRotation = currentRotation;
                state.prevSynthUT = currentUT;
                return;
            }

            Vector3 sample = ComputeLocalAngularVelocityDegPerSec(
                state.prevSynthRotation, currentRotation, deltaSeconds);
            state.smoothedAngularVelocity =
                ComputeEmaVector(state.smoothedAngularVelocity, sample, SynthAngularEmaAlpha);
            state.prevSynthRotation = currentRotation;
            state.prevSynthUT = currentUT;

            Vector3 rate = state.smoothedAngularVelocity;

            DriveSynthesizedGimbals(state, synth, rate, deltaSeconds);
            DriveSynthesizedControlSurfaces(state, synth, rate, deltaSeconds);
            if (synth.modPoses != null) SteerModPoses(synth, rate, IsGhostInAtmosphere(state), deltaSeconds);
            DriveSunTracking(state, synth, deltaSeconds);
        }

        /// <summary>
        /// S7: the running-loop phase for one loop at one recorded UT, wrapped into [0,1).
        ///
        /// Pure, so the cyclic arithmetic — the part most likely to be wrong and least likely to be
        /// noticed — is directly testable. A non-finite or non-positive clip length parks the loop
        /// at phase 0 rather than dividing by it.
        /// </summary>
        internal static float ComputeConverterLoopPhase(
            double currentUT, double activeSinceUT, float clipLengthSeconds)
        {
            if (clipLengthSeconds <= 0f || float.IsNaN(clipLengthSeconds) || float.IsInfinity(clipLengthSeconds))
                return 0f;
            double elapsed = currentUT - activeSinceUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed <= 0.0)
                return 0f;

            double cycles = elapsed / clipLengthSeconds;
            double phase = cycles - Math.Floor(cycles);
            if (phase < 0.0) phase += 1.0;
            // Guard the boundary: floating point can land phase at exactly 1.0 for a large
            // `cycles`, and a caller indexing phases[(int)(phase * N)] would then run off the end.
            if (phase >= 1.0) phase = 0.0;
            return (float)phase;
        }

        /// <summary>
        /// S7: resolves a wrapped phase onto a pair of adjacent sampled poses and the blend between
        /// them. The pair WRAPS — phase 11 of 12 blends toward phase 0, not toward a 13th slot —
        /// because the clip is cyclic and the sampler deliberately did not store a duplicate
        /// endpoint.
        /// </summary>
        internal static void ResolveConverterLoopBlend(
            float phase, int phaseCount, out int fromIndex, out int toIndex, out float blend)
        {
            fromIndex = 0;
            toIndex = 0;
            blend = 0f;
            if (phaseCount <= 0) return;
            if (phaseCount == 1) return;

            float scaled = Mathf.Clamp01(phase) * phaseCount;
            fromIndex = (int)scaled;
            if (fromIndex >= phaseCount) fromIndex = phaseCount - 1;
            toIndex = (fromIndex + 1) % phaseCount;
            blend = Mathf.Clamp01(scaled - fromIndex);
        }

        /// <summary>
        /// S7: advances every ACTIVE running loop on this ghost to the pose its recorded UT implies.
        /// Inactive loops are left exactly where they stopped, which is what a switched-off drill
        /// looks like — parked mid-stroke, not snapped to a home pose.
        /// </summary>
        private static void DriveConverterLoops(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            if (synth.converterLoops == null || synth.converterLoops.Count == 0) return;

            int driven = 0;
            for (int i = 0; i < synth.converterLoops.Count; i++)
            {
                ConverterLoopGhostInfo loop = synth.converterLoops[i];
                if (loop == null || !loop.active) continue;
                // The part is still folding out, and that clip owns the pieces.
                if (loop.followsDeploy && currentUT < loop.activeSinceUT) continue;
                if (loop.transforms == null || (loop.transforms.Count == 0 && loop.colorClip == null)) continue;

                float phase = ComputeConverterLoopPhase(
                    currentUT, loop.activeSinceUT, loop.clipLengthSeconds);
                if (loop.colorClip != null) WriteModClip(loop.colorClip, phase);

                for (int t = 0; t < loop.transforms.Count; t++)
                {
                    ConverterLoopTransformState ts = loop.transforms[t];
                    if (ts?.t == null || ts.phases == null || ts.phases.Length == 0) continue;

                    ResolveConverterLoopBlend(
                        phase, ts.phases.Length, out int from, out int to, out float blend);

                    WriteLoopPose(ts, from, to, blend);
                }
                driven++;
            }

            if (driven > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", ConverterLoopDriveRateKey(state.vesselName),
                    $"Converter loops driven: {driven} (vessel='{state.vesselName ?? "unknown"}')", 5.0);
        }

        /// <summary>Writes what the loop's clip writes, between two of its phases; the rest of the pose is the
        /// deploy clip's.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteLoopPose(ConverterLoopTransformState ts, int from, int to, float blend)
        {
            ConverterLoopPose a = ts.phases[from], b = ts.phases[to];
            if ((ts.written & LoopChannels.Position) != 0) ts.t.localPosition = Vector3.Lerp(a.pos, b.pos, blend);
            if ((ts.written & LoopChannels.Rotation) != 0) ts.t.localRotation = Quaternion.Slerp(a.rot, b.rot, blend);
            if ((ts.written & LoopChannels.Scale) != 0) ts.t.localScale = Vector3.Lerp(a.scale, b.scale, blend);
        }

        /// <summary>
        /// The rate-limit key of the "Converter loops driven" line: one per vessel name, so one
        /// ghost's always-running loop (a deployed scanner) cannot spend the slot another
        /// ghost's drill or ISRU line needs. Pure.
        /// </summary>
        internal static string ConverterLoopDriveRateKey(string vesselName)
        {
            return "converter-loop-drive-" + (vesselName ?? "unknown");
        }

        /// <summary>
        /// S7: starts or stops one part's running loop. Called by the ConverterActivated /
        /// ConverterDeactivated events, by the snapshot-start seed and by the loop-cycle reset.
        ///
        /// <paramref name="activeSinceUT"/> is the RECORDED event UT, which is what makes the whole
        /// thing scrub-safe: replaying the same recorded moment always lands on the same phase, so
        /// a rewound or looping replay is not merely close but identical.
        /// </summary>
        internal static bool ApplyConverterLoopState(
            GhostPlaybackState state, uint partPersistentId, bool active, double activeSinceUT)
        {
            GhostPartEventOutcome outcome = ApplyConverterLoopStateWithOutcome(
                state, partPersistentId, active, activeSinceUT);
            // Historical contract preserved exactly: the bool was true whenever a loop
            // for this pid was REACHED, including the deliberate ignore of a duplicate
            // activation. The outcome enum is what splits those two apart.
            return outcome == GhostPartEventOutcome.Applied
                || outcome == GhostPartEventOutcome.AlreadyInState;
        }

        /// <summary>
        /// P8 step 1 outcome-reporting core. Reports AlreadyInState when every loop
        /// matched for this pid was already active and the duplicate-activation ignore
        /// fired - the one case where "the handler ran and changed nothing" is
        /// deliberate rather than a resolution failure.
        /// </summary>
        internal static GhostPartEventOutcome ApplyConverterLoopStateWithOutcome(
            GhostPlaybackState state, uint partPersistentId, bool active, double activeSinceUT)
            => ApplyLoopStateWithOutcome(state, partPersistentId, active, activeSinceUT, deployDriven: false);

        /// <summary>
        /// Starts or stops the deploy-driven loops of one part
        /// (<see cref="ConverterLoopGhostInfo.followsDeploy"/>): called by the DeployableExtended /
        /// Retracted events with the UT the deploy motion ends and by the snapshot baseline's
        /// ModuleAnimationGroup isDeployed. The converter edges never touch these loops, and these
        /// calls never touch a converter-driven one.
        /// </summary>
        internal static GhostPartEventOutcome ApplyDeployDrivenLoopStateWithOutcome(
            GhostPlaybackState state, uint partPersistentId, bool deployed, double eventUT)
            => ApplyLoopStateWithOutcome(state, partPersistentId, deployed, eventUT, deployDriven: true);

        /// <summary>True when the part carries a deploy-driven loop (pure state read).</summary>
        internal static bool HasDeployDrivenLoop(GhostPlaybackState state, uint partPersistentId)
        {
            var loops = state?.synthesizedMotionInfos?.converterLoops;
            if (loops == null) return false;
            for (int i = 0; i < loops.Count; i++)
            {
                ConverterLoopGhostInfo loop = loops[i];
                if (loop != null && loop.followsDeploy && loop.partPersistentId == partPersistentId)
                    return true;
            }
            return false;
        }

        private static GhostPartEventOutcome ApplyLoopStateWithOutcome(
            GhostPlaybackState state, uint partPersistentId, bool active, double activeSinceUT,
            bool deployDriven)
        {
            var synth = state?.synthesizedMotionInfos;
            if (synth?.converterLoops == null) return GhostPartEventOutcome.NoFamilyState;

            bool matched = false;
            bool changed = false;
            for (int i = 0; i < synth.converterLoops.Count; i++)
            {
                ConverterLoopGhostInfo loop = synth.converterLoops[i];
                if (loop == null || loop.partPersistentId != partPersistentId) continue;
                if (loop.followsDeploy != deployDriven) continue;

                // Re-arming an ALREADY-active loop would restart it from phase 0 and produce a
                // visible hitch. A duplicate ConverterActivated (a snapshot seed followed by a
                // start-UT seed for the same part) is exactly that case, so it is ignored.
                if (active && loop.active) { matched = true; continue; }

                loop.active = active;
                if (active) loop.activeSinceUT = activeSinceUT;
                matched = true;
                changed = true;
            }

            if (!matched) return GhostPartEventOutcome.NoInfoForPart;
            return changed
                ? GhostPartEventOutcome.Applied
                : GhostPartEventOutcome.AlreadyInState;
        }

        /// <summary>
        /// S4: the jetpack plume gate. Pure, because it is the one place the three recorded EVA
        /// flags combine and the combination is the whole honesty of the feature.
        ///
        /// All three conditions are load-bearing:
        /// <list type="bullet">
        /// <item><description>THRUSTING is the signal itself, already debounced by the recorder so
        /// a single tap never reaches here.</description></item>
        /// <item><description>JETPACK DEPLOYED, because a stowed pack cannot thrust. The recorder
        /// reads the two flags independently and KSP recomputes JetpackIsThrusting from fuel flow,
        /// so the pair CAN disagree for a frame around a stow - and a plume from a stowed pack is
        /// the more visible of the two possible errors.</description></item>
        /// <item><description>NOT RAGDOLL. A tumbling kerbal is not flying, and stock cuts thrust
        /// when the FSM enters ragdoll. This is also where the ragdoll events earn their keep on the
        /// VISUAL side, given that the ragdoll POSE is deliberately not replayed.</description></item>
        /// </list>
        /// </summary>
        internal static bool ShouldEmitEvaJetpackPlume(bool deployed, bool thrusting, bool ragdoll)
            => thrusting && deployed && !ragdoll;

        /// <summary>
        /// S4: records one EVA flag change and reconciles the plume to the resulting gate.
        ///
        /// All six EVA event types route through here rather than each toggling the particle system
        /// itself, so the gate is evaluated in exactly one place and cannot drift between call sites.
        /// </summary>
        internal static void ApplyEvaState(GhostPlaybackState state, PartEventType type)
        {
            ApplyEvaStateWithOutcome(state, type);
        }

        /// <summary>
        /// P8 step 1 outcome-reporting core. The only non-apply here is an event type
        /// the flag reducer does not model (a null state, or a member routed to this
        /// arm by mistake), which is exactly UnhandledEventType.
        ///
        /// <paramref name="allowTransientEffects"/>, <paramref name="eventUT"/> and
        /// <paramref name="currentUT"/> are the part-event walk's own: they decide whether a thrust
        /// start puffs (<see cref="TryClaimEvaJetpackPuffBurst"/>). A caller with no walk (NaN UTs)
        /// is treated as a live event.
        /// </summary>
        internal static GhostPartEventOutcome ApplyEvaStateWithOutcome(
            GhostPlaybackState state, PartEventType type, bool allowTransientEffects = true,
            double eventUT = double.NaN, double currentUT = double.NaN,
            double trajectoryStartUT = double.NaN)
        {
            bool thrustStartEdge;
            if (!TryUpdateEvaFlags(state, type, out thrustStartEdge))
                return GhostPartEventOutcome.UnhandledEventType;
            bool puffBurst = TryClaimEvaJetpackPuffBurst(
                state, thrustStartEdge, allowTransientEffects, eventUT, currentUT, trajectoryStartUT);
            ReconcileEvaJetpackPlume(state, puffBurst);
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// How old (playback UT minus event UT, seconds) a thrust start may be and still puff.
        /// A walk that consumes older events is catching up (a ghost built mid-flight, a loop
        /// restart, a jump, a high-warp frame), and those starts are history.
        /// </summary>
        internal const double EvaJetpackPuffBurstMaxEventAgeSeconds = 1.0;

        /// <summary>
        /// A thrust start this close to (or before) its trajectory's start UT is a CONTINUATION,
        /// not a fresh start: a chain piece that begins while the kerbal is already thrusting
        /// (promotion, a seam) restarts its debounce at the piece start and so records a Started
        /// in its first frames, and the seam handover resets the thrust flag while the plume
        /// carries on. Puffing there would add a burst in the middle of a held thrust.
        /// </summary>
        internal const double EvaJetpackPuffBurstSeamWindowSeconds = 0.1;

        /// <summary>
        /// The jetpack puff burst gate (todo GHOST-EVA-JETPACK-PUFFS-INVISIBLE). A recorded burst
        /// is often only a few frames long, and at warp its Started and Stopped land in the same
        /// frame, so steady emission alone shows nothing: a thrust START puffs a burst of
        /// <see cref="GhostVisualBuilder.EvaJetpackPuffBurstCount"/> particles at once.
        ///
        /// Pure. Yes only when every one holds:
        /// <list type="bullet">
        /// <item><description>the START EDGE (thrusting false -> true, from the event, never from
        /// the per-frame self-heal), so a held burst puffs once;</description></item>
        /// <item><description>the plume gate's own conditions (pack out, not ragdolled);</description></item>
        /// <item><description>a walk that allows transient effects and a ghost whose FX are not
        /// suppressed (warp-hidden or out of the FX zone);</description></item>
        /// <item><description>a FRESH event, at most
        /// <see cref="EvaJetpackPuffBurstMaxEventAgeSeconds"/> behind the playback UT, so a
        /// catch-up walk does not stack every past burst into one fat puff;</description></item>
        /// <item><description>no burst yet in this walk (<paramref name="lastBurstWalkUT"/> is the
        /// playback UT of the walk that last puffed), so many starts consumed in one frame make
        /// at most one puff;</description></item>
        /// <item><description>not a continuation at the trajectory's start
        /// (<see cref="EvaJetpackPuffBurstSeamWindowSeconds"/>).</description></item>
        /// </list>
        /// NaN UTs (no walk context) pass the UT checks.
        /// </summary>
        internal static bool ShouldEmitEvaJetpackPuffBurst(
            bool thrustStartEdge, bool deployed, bool ragdoll, bool allowTransientEffects,
            bool fxSuppressed, double eventUT, double currentUT, double lastBurstWalkUT,
            double trajectoryStartUT = double.NaN)
        {
            if (!thrustStartEdge || !deployed || ragdoll) return false;
            if (!allowTransientEffects || fxSuppressed) return false;
            if (currentUT - eventUT > EvaJetpackPuffBurstMaxEventAgeSeconds) return false;
            if (currentUT == lastBurstWalkUT) return false;
            if (IsEvaThrustStartAtTrajectoryStart(eventUT, trajectoryStartUT)) return false;
            return true;
        }

        /// <summary>True when a thrust start lies within
        /// <see cref="EvaJetpackPuffBurstSeamWindowSeconds"/> after (or before) the trajectory's
        /// start; false when either UT is unknown.</summary>
        internal static bool IsEvaThrustStartAtTrajectoryStart(double eventUT, double trajectoryStartUT)
            => eventUT - trajectoryStartUT <= EvaJetpackPuffBurstSeamWindowSeconds;

        /// <summary>
        /// Applies <see cref="ShouldEmitEvaJetpackPuffBurst"/> to the ghost's state and, on a yes,
        /// claims the walk (stamps <c>evaJetpackPuffBurstWalkUT</c>), so a second start in the
        /// same walk is refused. Pure over the state (no Unity), so headless-testable.
        /// </summary>
        internal static bool TryClaimEvaJetpackPuffBurst(
            GhostPlaybackState state, bool thrustStartEdge, bool allowTransientEffects,
            double eventUT, double currentUT, double trajectoryStartUT = double.NaN)
        {
            if (state == null) return false;
            bool yes = ShouldEmitEvaJetpackPuffBurst(
                thrustStartEdge, state.evaJetpackDeployed, state.evaRagdoll, allowTransientEffects,
                state.visualFxSuppressed, eventUT, currentUT, state.evaJetpackPuffBurstWalkUT,
                trajectoryStartUT);
            if (thrustStartEdge && !yes)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", "eva-puff-burst-skipped",
                    "EVA jetpack puff burst skipped (vessel='" + (state.vesselName ?? "unknown") +
                    "' deployed=" + state.evaJetpackDeployed + " ragdoll=" + state.evaRagdoll +
                    " transient=" + allowTransientEffects + " fxSuppressed=" + state.visualFxSuppressed +
                    " age=" + (currentUT - eventUT).ToString("F2", CultureInfo.InvariantCulture) +
                    " sameWalk=" + (currentUT == state.evaJetpackPuffBurstWalkUT) +
                    " atTrajectoryStart=" + IsEvaThrustStartAtTrajectoryStart(eventUT, trajectoryStartUT) +
                    ")", 5.0);
            }
            if (yes) state.evaJetpackPuffBurstWalkUT = currentUT;
            return yes;
        }

        /// <summary>
        /// Whether a wanted puff burst can be emitted after a reconcile that ended in
        /// <paramref name="action"/>: only when the system exists and the ghost is active, i.e.
        /// it was just started (Build / Play) or was already playing. A deferred, unavailable or
        /// shut reconcile drops the burst: its moment is gone by the time the ghost shows.
        /// </summary>
        internal static bool CanEmitEvaJetpackPuffBurst(EvaPlumeReconcileAction action)
            => action == EvaPlumeReconcileAction.Build
                || action == EvaPlumeReconcileAction.Play
                || action == EvaPlumeReconcileAction.AlreadyPlaying;

        /// <summary>
        /// S4: folds one EVA event into the three playback flags. Returns false for an event type
        /// that is not an EVA one, so the caller skips the reconcile.
        ///
        /// Split out from <see cref="ApplyEvaState"/> so the BOOKKEEPING is headless-testable: the
        /// reconcile below has to compare a GameObject against null, which routes through a
        /// UnityEngine.Object ECall xUnit cannot host. Same pure-decision / Unity-applier division
        /// the rest of this file uses.
        /// </summary>
        ///
        /// It also reports the THRUST START EDGE: a ThrustStarted that found the thrust flag
        /// false. A repeated ThrustStarted (a seed followed by the recorded start) is not an edge,
        /// so it never asks for a second puff burst.
        /// </summary>
        internal static bool TryUpdateEvaFlags(
            GhostPlaybackState state, PartEventType type, out bool thrustStartEdge)
        {
            thrustStartEdge = false;
            if (state == null) return false;

            switch (type)
            {
                case PartEventType.EvaJetpackDeployed: state.evaJetpackDeployed = true; return true;
                case PartEventType.EvaJetpackStowed: state.evaJetpackDeployed = false; return true;
                case PartEventType.EvaJetpackThrustStarted:
                    thrustStartEdge = !state.evaJetpackThrusting;
                    state.evaJetpackThrusting = true;
                    return true;
                case PartEventType.EvaJetpackThrustStopped: state.evaJetpackThrusting = false; return true;
                case PartEventType.EvaRagdollStarted: state.evaRagdoll = true; return true;
                case PartEventType.EvaRagdollEnded: state.evaRagdoll = false; return true;
                default: return false;
            }
        }

        /// <summary>
        /// S4: what one plume reconcile should DO, as a pure function of the gate plus the facts
        /// only Unity can answer. Split out from <see cref="ReconcileEvaJetpackPlume"/> so the
        /// interesting decision - in particular the inactive-hierarchy case, which is the one that
        /// shipped broken - is headless-testable; the Unity reads and the build / Play / Stop calls
        /// stay in the impure wrapper.
        /// </summary>
        internal enum EvaPlumeReconcileAction
        {
            /// <summary>Gate shut and nothing playing: no work.</summary>
            None,
            /// <summary>Gate shut but the system is still emitting: stop it.</summary>
            Stop,
            /// <summary>Gate open, hierarchy active, no system yet: build one, then play it.</summary>
            Build,
            /// <summary>Gate open, hierarchy active, system exists and is idle: start it.</summary>
            Play,
            /// <summary>Gate open and the system is already emitting: no work.</summary>
            AlreadyPlaying,
            /// <summary>
            /// Gate open but the ghost is NOT active in the hierarchy, so neither building nor
            /// playing would take effect. Do nothing THIS call; the per-frame self-heal retries once
            /// the ghost is shown.
            /// </summary>
            DeferInactiveHierarchy,
            /// <summary>A previous build failed (no additive shader): never retry.</summary>
            Unavailable,
        }

        /// <summary>
        /// THE INACTIVE-HIERARCHY CASE IS THE WHOLE REASON THIS IS A NAMED FUNCTION. Unity's
        /// <c>ParticleSystem.Play()</c> on a system that is not <c>activeInHierarchy</c> is a SILENT
        /// no-op - it neither throws nor sets <c>isPlaying</c> - and a ghost spends a genuinely
        /// reachable part of its life inactive: <c>BuildTimelineGhostFromSnapshot</c> ends with
        /// <c>root.SetActive(false)</c>, and the spawn-time prefix replay inside
        /// <c>ApplyPartEvents</c> runs BEFORE <c>ActivateGhostVisualsIfNeeded</c>. So a ghost whose
        /// playback cursor lands inside a thrust burst consumed its <c>EvaJetpackThrustStarted</c>
        /// against an inactive hierarchy, the Play no-opped, and - because this reconcile was
        /// EVENT-driven only - nothing ever tried again. The plume stayed dark for the whole burst
        /// while the log claimed it was emitting.
        ///
        /// Deferring the BUILD as well (rather than building and failing to play) keeps the laziness
        /// claim honest: a ghost that is never shown allocates nothing at all.
        /// </summary>
        internal static EvaPlumeReconcileAction ClassifyEvaPlumeReconcile(
            bool wanted, bool hasPlume, bool unavailable, bool hierarchyActive, bool isPlaying)
        {
            if (!wanted)
                return hasPlume && isPlaying ? EvaPlumeReconcileAction.Stop : EvaPlumeReconcileAction.None;

            // Checked BEFORE `unavailable` and before the build: an inactive ghost is a
            // RETRY-LATER, not a permanent failure, and conflating the two would either mark a
            // perfectly good ghost permanently unavailable or allocate for one never shown.
            if (!hierarchyActive)
                return EvaPlumeReconcileAction.DeferInactiveHierarchy;

            if (unavailable) return EvaPlumeReconcileAction.Unavailable;
            if (!hasPlume) return EvaPlumeReconcileAction.Build;
            return isPlaying ? EvaPlumeReconcileAction.AlreadyPlaying : EvaPlumeReconcileAction.Play;
        }

        /// <summary>
        /// S4: brings the plume into line with the flags. Builds it LAZILY on the first moment it is
        /// wanted AND showable, so an EVA ghost that never fires its pack - or is never shown -
        /// allocates no particle system, and a non-EVA ghost never reaches here at all.
        ///
        /// Called BOTH from the six EVA events (immediate response) and once per rendered frame
        /// while the recording says the pack is firing
        /// (<see cref="UpdateEvaJetpackPlumeForFrame"/>). The per-frame call is what makes it
        /// SELF-HEALING, exactly as launch dust already is: whatever the hierarchy was doing when
        /// the event arrived, the first frame the ghost is actually visible starts the plume.
        ///
        /// Logging is DECISION-VS-TRUTH, per the named anomaly class the render tracers use: the
        /// success line is emitted only after reading <c>isPlaying</c> BACK and finding it true. It
        /// used to be emitted on the strength of having called Play, which is exactly how a total
        /// no-op logged as a success.
        /// </summary>
        internal static void ReconcileEvaJetpackPlume(GhostPlaybackState state)
        {
            ReconcileEvaJetpackPlume(state, puffBurst: false);
        }

        /// <summary>
        /// The reconcile, also emitting a puff burst when <paramref name="puffBurst"/> asks for one
        /// and the action leaves a playing system on an active ghost
        /// (<see cref="CanEmitEvaJetpackPuffBurst"/>). <c>ParticleSystem.Emit</c> places the
        /// particles at once, so a burst whose Stopped arrives in the same frame still shows: the
        /// Stop that follows is <c>StopEmitting</c>, which lets emitted particles live out their
        /// lifetime.
        /// </summary>
        internal static void ReconcileEvaJetpackPlume(GhostPlaybackState state, bool puffBurst)
        {
            if (state == null) return;

            bool wanted = ShouldEmitEvaJetpackPlume(
                state.evaJetpackDeployed, state.evaJetpackThrusting, state.evaRagdoll);

            // Every Unity read happens ONCE, here, and is handed to the pure classifier. A PLAIN
            // reference check guards the info object first: comparing a null ParticleSystem against
            // null would still route through UnityEngine.Object's overloaded operator.
            bool hasPlume = state.evaJetpackPlumeInfo != null;
            ParticleSystem ps = hasPlume ? state.evaJetpackPlumeInfo.particles : null;
            bool isPlaying = hasPlume && ps != null && ps.isPlaying;
            bool hierarchyActive = state.ghost != null && state.ghost.activeInHierarchy;

            EvaPlumeReconcileAction action = ClassifyEvaPlumeReconcile(
                wanted, hasPlume, state.evaJetpackPlumeUnavailable, hierarchyActive, isPlaying);

            ApplyEvaPlumeReconcileAction(state, action, ps);

            if (!puffBurst) return;
            if (ShouldSuppressVisualFx(ReadWarpRateForPuffBurst()))
            {
                ParsekLog.VerboseRateLimited("GhostVisual", "eva-puff-burst-dropped",
                    "EVA jetpack puff burst dropped (vessel='" + (state.vesselName ?? "unknown") +
                    "' warp above the FX limit)", 5.0);
                return;
            }
            if (!CanEmitEvaJetpackPuffBurst(action))
            {
                ParsekLog.VerboseRateLimited("GhostVisual", "eva-puff-burst-dropped",
                    "EVA jetpack puff burst dropped (vessel='" + (state.vesselName ?? "unknown") +
                    "' action=" + action + ")", 5.0);
                return;
            }

            ps = state.evaJetpackPlumeInfo != null ? state.evaJetpackPlumeInfo.particles : null;
            if (ps == null) return;
            ps.Emit(GhostVisualBuilder.EvaJetpackPuffBurstCount);
            ParsekLog.VerboseRateLimited("GhostVisual", "eva-puff-burst",
                "EVA jetpack puff burst (vessel='" + (state.vesselName ?? "unknown") +
                "' count=" + GhostVisualBuilder.EvaJetpackPuffBurstCount +
                " action=" + action + " particles=" + ps.particleCount + ")", 5.0);
        }

        // The live warp rate, behind NoInlining so the Unity read never inlines into a method a
        // headless test reaches.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static float ReadWarpRateForPuffBurst() => TimeWarp.CurrentRate;

        private static void ApplyEvaPlumeReconcileAction(
            GhostPlaybackState state, EvaPlumeReconcileAction action, ParticleSystem ps)
        {
            switch (action)
            {
                case EvaPlumeReconcileAction.None:
                case EvaPlumeReconcileAction.AlreadyPlaying:
                case EvaPlumeReconcileAction.Unavailable:
                    return;

                case EvaPlumeReconcileAction.Stop:
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    return;

                case EvaPlumeReconcileAction.DeferInactiveHierarchy:
                    // Not a failure, and deliberately not silent: this is the state the spawn prefix
                    // replay is ALWAYS in, so it has to be greppable when a plume is reported
                    // missing.
                    ParsekLog.VerboseRateLimited("GhostVisual", "eva-plume-deferred",
                        "EVA jetpack plume deferred (vessel='" + (state.vesselName ?? "unknown") +
                        "'): ghost not active in hierarchy, so Play() would silently no-op; " +
                        "retrying on the first rendered frame", 5.0);
                    return;

                case EvaPlumeReconcileAction.Build:
                    state.evaJetpackPlumeInfo = GhostVisualBuilder.TryBuildEvaJetpackPlume(
                        state.ghost, state.vesselName);
                    if (state.evaJetpackPlumeInfo == null)
                    {
                        state.evaJetpackPlumeUnavailable = true;
                        return;
                    }
                    ps = state.evaJetpackPlumeInfo.particles;
                    goto case EvaPlumeReconcileAction.Play;

                case EvaPlumeReconcileAction.Play:
                    if (ps == null) return;
                    ps.Play();

                    // TRUTH, read back rather than assumed.
                    if (ps.isPlaying)
                    {
                        ParsekLog.VerboseRateLimited("GhostVisual", "eva-plume",
                            "EVA jetpack plume emitting (vessel='" + (state.vesselName ?? "unknown") +
                            "' deployed=" + state.evaJetpackDeployed +
                            " thrusting=" + state.evaJetpackThrusting +
                            " ragdoll=" + state.evaRagdoll + ")", 5.0);
                    }
                    else
                    {
                        // WARN, not Verbose: the hierarchy WAS active, so the deferral branch did not
                        // apply and Play() should have taken. Anything reaching here is an unmodelled
                        // refusal, and the render tracers' convention is that a decision-vs-truth
                        // mismatch nobody predicted is loud.
                        ParsekLog.Warn("GhostVisual",
                            "EVA jetpack plume did NOT start after Play() (vessel='" +
                            (state.vesselName ?? "unknown") + "' hierarchyActive=true deployed=" +
                            state.evaJetpackDeployed + " thrusting=" + state.evaJetpackThrusting +
                            " ragdoll=" + state.evaRagdoll +
                            ") - the gate opened but the system stayed idle");
                    }
                    return;
            }
        }

        /// <summary>
        /// S4 per-frame self-heal, called from <c>ApplyFrameVisuals</c> beside the launch-dust drive.
        /// Gated on the ONE flag that can want a plume, so a non-EVA ghost - i.e. essentially every
        /// ghost - pays a single bool field read per frame and nothing more.
        ///
        /// It exists because the event-driven reconcile alone is not enough: see
        /// <see cref="ClassifyEvaPlumeReconcile"/> for the inactive-hierarchy no-op it repairs.
        /// Launch dust gets the same property for free by re-calling Play every frame; this plume is
        /// event-driven, so it needs the retry stated explicitly.
        /// </summary>
        internal static void UpdateEvaJetpackPlumeForFrame(GhostPlaybackState state)
        {
            if (state == null || !state.evaJetpackThrusting) return;
            ReconcileEvaJetpackPlume(state);
        }

        private static void DriveSynthesizedGimbals(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth,
            Vector3 rate, double deltaSeconds)
        {
            if (synth.gimbals == null || synth.gimbals.Count == 0) return;

            for (int i = 0; i < synth.gimbals.Count; i++)
            {
                GimbalGhostInfo g = synth.gimbals[i];
                if (g?.gimbalTransforms == null || g.gimbalTransforms.Count == 0) continue;

                // A gimbal only steers while its engine is LIT. A cold engine's bell hangs neutral;
                // easing there rather than snapping keeps a shutdown from popping the nozzle.
                bool lit = IsAnyEnginePowerOnPart(state, g.partPersistentId);
                float targetX = lit
                    ? ComputeSynthDeflectionDegrees(rate.x, GimbalGainDegPerDegPerSec, g.gimbalRangeDegrees)
                    : 0f;
                float targetY = lit
                    ? ComputeSynthDeflectionDegrees(rate.y, GimbalGainDegPerDegPerSec, g.gimbalRangeDegrees)
                    : 0f;

                g.currentDeflection = new Vector2(
                    SlewTowardDegrees(g.currentDeflection.x, targetX, SynthDeflectionSlewDegPerSec, deltaSeconds),
                    SlewTowardDegrees(g.currentDeflection.y, targetY, SynthDeflectionSlewDegPerSec, deltaSeconds));

                Quaternion offset =
                    Quaternion.AngleAxis(g.currentDeflection.x, Vector3.right)
                    * Quaternion.AngleAxis(g.currentDeflection.y, Vector3.up);

                for (int t = 0; t < g.gimbalTransforms.Count && t < g.neutralRotations.Count; t++)
                {
                    Transform tr = g.gimbalTransforms[t];
                    if (tr == null) continue;
                    tr.localRotation = g.neutralRotations[t] * offset;
                }

                ReaimGimbalLookAtConstraints(g);
            }
        }

        /// <summary>
        /// Stock FXModuleLookAtConstraint re-aims its movers every frame; the ghost only needs to
        /// when the gimbal pose it rides on changed, so this writes only on a new deflection.
        /// </summary>
        private static void ReaimGimbalLookAtConstraints(GimbalGhostInfo g)
        {
            if (g?.lookAtConstraints == null || g.lookAtConstraints.Count == 0) return;
            if (!ShouldReaimLookAtConstraints(g.lookAtDeflection, g.currentDeflection)) return;
            ApplyLookAtConstraints(g.lookAtConstraints);
            g.lookAtDeflection = g.currentDeflection;
        }

        /// <summary>True when the deflection the constraints were last aimed at differs (NaN = never aimed).</summary>
        internal static bool ShouldReaimLookAtConstraints(Vector2 lastAimed, Vector2 current)
        {
            if (float.IsNaN(lastAimed.x) || float.IsNaN(lastAimed.y)) return true;
            return lastAimed.x != current.x || lastAimed.y != current.y;
        }

        /// <summary>Passes a pair of arms that aim at each other gets; the slowest known (AirplanePlus kruegerflap) settles in about 10.</summary>
        internal const int LookAtSettlePasses = 16;
        /// <summary>|dot| of a mover's rotation before and after a pass above which it stands still (about 0.1 degrees).</summary>
        private const float LookAtSettledDot = 0.9999995f;

        /// <summary>
        /// Calls <paramref name="flag"/> for every constraint whose target hangs under a mover of a
        /// LATER constraint (<paramref name="targetUnderMover"/>: target's index, mover's index).
        /// </summary>
        internal static void FlagAimsAtLaterMovers(int count, System.Func<int, int, bool> targetUnderMover,
            System.Action<int> flag)
        {
            for (int i = 0; i < count; i++)
                for (int later = i + 1; later < count; later++)
                    if (targetUnderMover(i, later))
                    {
                        flag(i);
                        break;
                    }
        }

        /// <summary>
        /// Applies a part's transform constraints. The live part runs its list every LateUpdate, so
        /// two arms that aim at each other's tips settle over a few frames; the ghost applies the
        /// list once per pose write, so such a list is repeated until nothing turns any more.
        /// </summary>
        internal static void ApplyLookAtConstraints(List<LookAtConstraintGhostInfo> constraints)
        {
            if (constraints == null) return;
            bool settles = false;
            for (int i = 0; i < constraints.Count && !settles; i++)
                settles = constraints[i] != null && constraints[i].aimsAtLaterMover;
            for (int pass = 0; pass < (settles ? LookAtSettlePasses : 1); pass++)
                if (!ApplyLookAtConstraintsOnce(constraints)) return;
        }

        /// <summary>
        /// One pass in list (config) order; true when a look-at still turned its mover. Stock
        /// <c>FXModuleLookAtConstraint.Track</c> (KSP 1.12.5, decompiled): every mover
        /// <c>LookAt(target, part.transform.up)</c>. ReStock (Restock.dll, decompiled):
        /// <c>LookAtConstraint.Update</c> sets <c>rotation = LookRotation(target.position -
        /// mover.position, mover.up)</c>; <c>CopyRotationConstraint</c> / <c>CopyPositionConstraint</c>
        /// copy the target's rotation / position, local when <c>isLocal</c>, else world.
        /// <c>ModuleAdvancedLookAtConstraint</c> (DeployableEngines.dll, decompiled) is ReStock's
        /// look-at with the target's own up. KSPWheel <c>ConstraintData.updateLookLocked</c> (KSPWheel.dll,
        /// decompiled) turns the mover about one axis by the target's bearing in the mover's own frame.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ApplyLookAtConstraintsOnce(List<LookAtConstraintGhostInfo> constraints)
        {
            bool turned = false;
            for (int i = 0; i < constraints.Count; i++)
            {
                LookAtConstraintGhostInfo c = constraints[i];
                if (c?.target == null || c.movers == null) continue;
                switch (c.kind)
                {
                    case GhostTransformConstraintKind.LookAtPartUp:
                    {
                        if (c.upReference == null) break;
                        Vector3 up = c.upReference.up;
                        for (int m = 0; m < c.movers.Count; m++)
                        {
                            Transform mover = c.movers[m];
                            if (mover == null) continue;
                            Quaternion before = mover.rotation;
                            mover.LookAt(c.target, up);
                            turned |= Mathf.Abs(Quaternion.Dot(before, mover.rotation)) < LookAtSettledDot;
                        }
                        break;
                    }
                    case GhostTransformConstraintKind.LookAtSelfUp:
                    case GhostTransformConstraintKind.LookAtTargetUp:
                        for (int m = 0; m < c.movers.Count; m++)
                        {
                            Transform mover = c.movers[m];
                            if (mover == null) continue;
                            Vector3 forward = c.target.position - mover.position;
                            if (!IsUsableLookDirection(forward)) continue;
                            Quaternion before = mover.rotation;
                            mover.rotation = Quaternion.LookRotation(forward,
                                c.kind == GhostTransformConstraintKind.LookAtTargetUp ? c.target.up : mover.up);
                            turned |= Mathf.Abs(Quaternion.Dot(before, mover.rotation)) < LookAtSettledDot;
                        }
                        break;
                    case GhostTransformConstraintKind.LookLocked:
                        for (int m = 0; m < c.movers.Count; m++)
                        {
                            Transform mover = c.movers[m];
                            if (mover == null || c.lockedAxis < 0) continue;
                            float turn = LockedLookDegrees(
                                mover.InverseTransformPoint(c.target.position), c.lockedAxis) + c.lockedOffsetDegrees;
                            if (float.IsNaN(turn)) continue;
                            mover.localRotation *= Quaternion.AngleAxis(turn,
                                c.lockedAxis == 0 ? Vector3.right : c.lockedAxis == 1 ? Vector3.up : Vector3.forward);
                            turned |= Mathf.Abs(Mathf.DeltaAngle(turn, 0f)) > LockedLookSettledDegrees;
                        }
                        break;
                    case GhostTransformConstraintKind.CopyRotation:
                        for (int m = 0; m < c.movers.Count; m++)
                        {
                            Transform mover = c.movers[m];
                            if (mover == null) continue;
                            if (c.isLocal) mover.localRotation = c.target.localRotation;
                            else mover.rotation = c.target.rotation;
                        }
                        break;
                    case GhostTransformConstraintKind.CopyPosition:
                        for (int m = 0; m < c.movers.Count; m++)
                        {
                            Transform mover = c.movers[m];
                            if (mover == null) continue;
                            if (c.isLocal) mover.localPosition = c.target.localPosition;
                            else mover.position = c.target.position;
                        }
                        break;
                }
            }
            return turned;
        }

        private const float LockedLookSettledDegrees = 0.1f;

        /// <summary>Pure: the target's bearing about one of the mover's own axes, in degrees.</summary>
        internal static float LockedLookDegrees(Vector3 target, int axis)
        {
            double bearing = axis == 0 ? -System.Math.Atan2(target.y, target.z)
                : axis == 1 ? System.Math.Atan2(target.x, target.z)
                : -System.Math.Atan2(target.x, target.y);
            return (float)(bearing * (180.0 / System.Math.PI));
        }

        /// <summary>
        /// False for a zero, NaN or infinite aim direction. ReStock would set the identity
        /// rotation there (Unity's LookRotation of a zero vector); the ghost keeps the mover's
        /// pose instead, since the two transforms only coincide in a broken model.
        /// </summary>
        internal static bool IsUsableLookDirection(Vector3 direction)
        {
            float sq = direction.x * direction.x + direction.y * direction.y + direction.z * direction.z;
            return sq > 1e-12f && !float.IsNaN(sq) && !float.IsInfinity(sq);
        }

        private static void DriveSynthesizedControlSurfaces(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth,
            Vector3 rate, double deltaSeconds)
        {
            if (synth.controlSurfaces == null || synth.controlSurfaces.Count == 0) return;

            // Aero surfaces only work in air. Vacuum (or an unresolvable body) drives them to
            // neutral rather than leaving them cocked from the last atmospheric frame.
            bool inAtmosphere = IsGhostInAtmosphere(state);

            for (int i = 0; i < synth.controlSurfaces.Count; i++)
            {
                ControlSurfaceGhostInfo c = synth.controlSurfaces[i];
                if (c?.surfaceTransforms == null || c.surfaceTransforms.Count == 0) continue;

                // PRECEDENCE (risk 4): a DEPLOYED deployable pose of the same surface owns this
                // transform. An extended airbrake is a brake pose, and S2 is mid-clip or holding
                // it; deflecting on top would fight the transition.
                if (IsDeployablePoseHeldForSurface(state, c.partPersistentId, c.moduleIndex))
                    continue;

                float bodyRate = 0f;
                if (!c.ignorePitch) bodyRate += rate.x;
                if (!c.ignoreYaw) bodyRate += rate.y;
                if (!c.ignoreRoll) bodyRate += rate.z;

                float target = inAtmosphere
                    ? ComputeSynthDeflectionDegrees(
                        bodyRate, ControlSurfaceGainDegPerDegPerSec, c.rangeDegrees)
                    : 0f;
                c.currentDeflection = SlewTowardDegrees(
                    c.currentDeflection, target, SynthDeflectionSlewDegPerSec, deltaSeconds);

                Quaternion offset = Quaternion.AngleAxis(c.currentDeflection, Vector3.right);
                for (int t = 0; t < c.surfaceTransforms.Count && t < c.neutralRotations.Count; t++)
                {
                    Transform tr = c.surfaceTransforms[t];
                    if (tr == null) continue;
                    tr.localRotation = ControlSurfaceRest(c, t) * offset;
                }
            }
        }

        private static void DriveSunTracking(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double deltaSeconds)
        {
            if (synth.sunTrackers == null || synth.sunTrackers.Count == 0) return;

            for (int i = 0; i < synth.sunTrackers.Count; i++)
            {
                SunTrackingGhostInfo s = synth.sunTrackers[i];
                if (s?.pivotTransform == null) continue;

                // PRECEDENCE (risk 4): transition > tracking. A panel only tracks once it is fully
                // deployed and nothing is animating it.
                if (!IsDeployablePoseFullyDeployedForTracker(state, s))
                {
                    // DISCRIMINATOR 1 of 3. A tracking panel that never aims has exactly three
                    // possible reasons and they need different fixes; this line says which, so the
                    // next red is one read rather than a re-flight. (The others are at the target and the aim.)
                    // IsVerboseEnabled-guarded because the rate limiter cannot stop the CALLER from
                    // building the string: this runs every frame for every stowed panel on every
                    // ghost, and a stowed panel is the common case.
                    if (ParsekLog.IsVerboseEnabled)
                    {
                        ParsekLog.VerboseRateLimited("GhostVisual",
                            $"sun-track-gate-{s.partPersistentId}-{s.moduleIndex}",
                            $"Sun tracking held (gate closed) pid={s.partPersistentId}: " +
                            DescribeDeployableGateForPart(state, s.partPersistentId, s.moduleIndex), 30.0);
                    }

                    // TRANSITION > TRACKING, in its strong form: while a clip is actually RUNNING
                    // we must not write the pivot AT ALL. On many tracking panels the pivot is one
                    // of the transforms the deploy animation itself moves, so easing it toward
                    // neutral here would overwrite UpdateActiveDeployables' write from earlier in
                    // the same frame and make the retract judder. Drop the bookkeeping and let S2
                    // own the transform; the ease-back below is only for a panel that is stowed
                    // and static, where nothing else is writing it.
                    ReleaseSunPitch(s.pitch);
                    if (IsDeployableTransitionRunningForTracker(state, s))
                    {
                        s.currentAngleDegrees = 0f;
                        s.hasAimed = false;
                        continue;
                    }
                    if (s.hasAimed)
                    {
                        s.currentAngleDegrees = SlewTowardDegrees(
                            s.currentAngleDegrees, 0f, SunTrackingSlewDegPerSec, deltaSeconds);
                        ApplySunTrackingAngle(s);
                        if (Math.Abs(s.currentAngleDegrees) <= 0.01f) s.hasAimed = false;
                    }
                    continue;
                }

                Transform pivot = s.pivotTransform;
                CelestialBody target = ResolveTrackingBody(state, s.target);
                if (target == null)
                {
                    // DISCRIMINATOR 3 of 3: a tracker of the planet the ship is at, before the ghost knows it.
                    if (ParsekLog.IsVerboseEnabled)
                        ParsekLog.VerboseRateLimited("GhostVisual",
                            $"sun-track-target-{s.partPersistentId}-{s.moduleIndex}",
                            $"Sun tracking held (no target) pid={s.partPersistentId}: midx={s.moduleIndex} " +
                            $"target={s.target} body='{state.lastInterpolatedBodyName}'", 30.0);
                    continue;
                }

                // BOTH the axis and the reference are read in the PIVOT'S OWN NEUTRAL FRAME, and
                // that is the whole of the 2026-08-11 H36 fix. ApplySunTrackingAngle POST-multiplies
                // (neutralRotation * AngleAxis(angle, axisLocal)), so the world axis the applied
                // angle actually turns about is parentRotation * neutralRotation * axisLocal — not
                // the parent's own up, which is what this used to measure against. Two consequences,
                // both real:
                //   * the measured angle was expressed about a different axis than the one it was
                //     applied about whenever the pivot's neutral rotation was not identity, and
                //   * the reference direction (the pivot's neutral forward) could land PARALLEL to
                //     the parent's up, at which point its projection into the aim plane vanished,
                //     TryComputeAimAngleDegrees answered false every frame, and the panel never
                //     tracked at all. That is exactly what solarPanelOX10C did in the H36 flight.
                // In the pivot's own frame the reference is perpendicular to the axis BY
                // CONSTRUCTION (see ResolveSunTrackingReferenceLocal), so the only remaining "hold"
                // is the legitimate one: the Sun lying along the rotation axis.
                //
                // This is also what stock does. ModuleDeployablePart tracks with
                // `Atan2(pivot.InverseTransformPoint(sun).x, ....z)` applied as
                // `pivot.rotation * Euler(0, y, 0)` — the pivot's own local +Y as the axis and its
                // own local +Z as the zero-angle reference.
                // MirroredTurn: on a model with a negative scale above the pivot the neutral pose and the
                // sense of the turn are seen through it.
                Quaternion parentRotation =
                    pivot.parent != null ? pivot.parent.rotation : Quaternion.identity;
                Quaternion neutralWorld = parentRotation * MirroredTurn(s.neutralRotation, s.parentSigns);
                Vector3 axisWorld = neutralWorld * ResolveSunTrackingAxisLocal(s.axisLocal);
                Vector3 referenceForward = neutralWorld * ResolveSunTrackingReferenceLocal(s.axisLocal);
                Vector3 toSun = (Vector3)(target.position - (Vector3d)pivot.position);

                if (!TryComputeAimAngleDegrees(
                        toSun, axisWorld, referenceForward,
                        out float aim, out float targetPerp, out float referencePerp))
                {
                    // DISCRIMINATOR 2 of 3. The gate is OPEN here, so this is the geometric hold —
                    // and the two projection magnitudes say which of the three degeneracies it is.
                    // Same per-frame string-building guard as the gate line above: a hold persists
                    // for as long as the geometry does, so this would run every frame.
                    if (ParsekLog.IsVerboseEnabled)
                    {
                        ParsekLog.VerboseRateLimited("GhostVisual",
                            $"sun-track-aim-{s.partPersistentId}",
                            $"Sun tracking held (aim unresolved) pid={s.partPersistentId}: " +
                            $"targetPerp={targetPerp.ToString("R", CultureInfo.InvariantCulture)} " +
                            $"referencePerp={referencePerp.ToString("R", CultureInfo.InvariantCulture)} " +
                            $"toSun={toSun.magnitude.ToString("R", CultureInfo.InvariantCulture)} " +
                            $"axisWorld={axisWorld} — a near-zero targetPerp is the Sun lying along " +
                            "the pivot axis (a legitimate hold); a near-zero referencePerp is a " +
                            "frame bug", 30.0);
                    }
                    DriveSunPitch(s, toSun, 0f, deltaSeconds);
                    continue;
                }

                s.currentAngleDegrees = SlewTowardDegrees(
                    s.currentAngleDegrees, SunTrackingTurn(s, aim), SunTrackingSlewDegPerSec, deltaSeconds);
                s.hasAimed = true;
                ApplySunTrackingAngle(s);
                DriveSunPitch(s, toSun, aim - TurnSense(s.parentSigns) * s.currentAngleDegrees, deltaSeconds);
            }
        }

        /// <summary>
        /// The body a tracker turns to, as stock's <c>ModuleDeployablePart.OnStart</c> picks it from
        /// <c>trackingMode</c>; CURRENT follows the ship to its next planet.
        /// </summary>
        private static CelestialBody ResolveTrackingBody(
            GhostPlaybackState state, ModuleDeployablePart.TrackingMode mode)
        {
            switch (mode)
            {
                case ModuleDeployablePart.TrackingMode.HOME: return Planetarium.fetch?.Home;
                case ModuleDeployablePart.TrackingMode.CURRENT: return ResolveCachedGhostBody(state);
                default: return Planetarium.fetch?.Sun;
            }
        }

        /// <summary>Pure: an aim angle turned by the module's offset, kept within half a turn.</summary>
        internal static float WithAlignmentOffset(float aimDegrees, float offsetDegrees)
        {
            float angle = aimDegrees + offsetDegrees;
            while (angle > 180f) angle -= 360f;
            while (angle < -180f) angle += 360f;
            return angle;
        }

        /// <summary>
        /// Pure: the angle off the target a tracker comes to rest at: the module's own offset, plus half
        /// a turn on a pivot whose model is mirrored along local x. Stock takes the target's position
        /// with <c>Transform.InverseTransformPoint</c>, which divides by the scale, and turns the pivot
        /// by <c>Atan2(x, z)</c> each frame (decompiled <c>ModuleDeployablePart.CalculateTracking</c>):
        /// with x mirrored every turn goes away from the target until the pivot points straight away
        /// from it (Heat Control's largest folding conformal radiator, whose model is scaled by -0.122).
        /// Exact when x and z are both mirrored, or when the module has no offset of its own; with only
        /// one of the two mirrored an own offset would count the other way round (no known part).
        /// </summary>
        internal static float StockTrackingOffset(SunTrackingGhostInfo s)
            => s.alignmentOffsetDegrees + (s.mirrored ? 180f : 0f);

        /// <summary>
        /// Pure: how a local turn stands in its parent's <c>Transform.rotation</c> when the scales above it
        /// turn some axes around. Unity keeps those signs apart from the rotation, so the turn is seen
        /// through them (KIU's left solar panels are the right ones with one axis scaled by -1).
        /// </summary>
        internal static Quaternion MirroredTurn(Quaternion local, Vector3 signs)
            => new Quaternion(local.x * signs.y * signs.z, local.y * signs.x * signs.z,
                local.z * signs.x * signs.y, local.w);

        /// <summary>Pure: 1, or -1 where a local turn about the pivot's up runs the other way round.</summary>
        internal static float TurnSense(Vector3 signs) => signs.x * signs.z < 0f ? -1f : 1f;

        /// <summary>Pure: the local angle a tracker turns to for an aim measured in the world.</summary>
        internal static float SunTrackingTurn(SunTrackingGhostInfo s, float aimDegrees)
            => TurnSense(s.parentSigns) * WithAlignmentOffset(aimDegrees, StockTrackingOffset(s));

        private static void ApplySunTrackingAngle(SunTrackingGhostInfo s)
        {
            if (s?.pivotTransform == null) return;
            // Same resolver the aim used, so the angle is applied about the axis it was measured
            // about. These two used to drift apart and that was half the H36 sun-tracking defect.
            s.pivotTransform.localRotation = s.neutralRotation
                * Quaternion.AngleAxis(s.currentAngleDegrees, ResolveSunTrackingAxisLocal(s.axisLocal));
        }

        /// <summary>
        /// The pivot's rotation axis IN ITS OWN LOCAL FRAME, normalised, with the stock default
        /// (local up / +Y, what <c>ModuleDeployablePart</c> rotates about) as the fallback for an
        /// unusable stored axis. Pure Vector3 math — no native call — so it is headless-testable.
        /// </summary>
        internal static Vector3 ResolveSunTrackingAxisLocal(Vector3 axisLocal)
            => axisLocal.sqrMagnitude > 0.0001f ? axisLocal.normalized : Vector3.up;

        /// <summary>
        /// The ZERO-ANGLE REFERENCE direction in the pivot's own local frame: the direction that
        /// ends up pointing at the Sun when the tracking angle is applied.
        ///
        /// Local +Z, matching stock (<c>Atan2(sunLocal.x, sunLocal.z)</c> is measured from the
        /// pivot's own +Z), except that it is explicitly ORTHOGONALISED against the axis and
        /// swapped for +X if the axis happens to be +Z. That guarantee is the point: a reference
        /// with no component in the aim plane makes the aim unresolvable, and a panel whose
        /// reference silently degenerated is a panel that never tracks — the H36 red.
        /// </summary>
        internal static Vector3 ResolveSunTrackingReferenceLocal(Vector3 axisLocal)
        {
            Vector3 axis = ResolveSunTrackingAxisLocal(axisLocal);
            Vector3 candidate = Vector3.forward;
            if (Math.Abs(Vector3.Dot(candidate, axis)) > 0.9f) candidate = Vector3.right;

            Vector3 perpendicular = candidate - axis * Vector3.Dot(candidate, axis);
            return perpendicular.sqrMagnitude > 1e-6f ? perpendicular.normalized : Vector3.forward;
        }

        /// <summary>The deployable gate's own state for one part, as a grep-stable one-liner. Shared
        /// by the runtime hold log and the in-game cell's failure message so both read alike.</summary>
        internal static string DescribeDeployableGateForPart(
            GhostPlaybackState state, uint partPersistentId, int moduleIndex = 0)
        {
            if (state?.deployableInfos == null)
                return "deployable=no-dictionary (treated as deployed)";
            if (!state.deployableInfos.TryGetValue(partPersistentId, out DeployableGhostInfo d)
                || d == null)
            {
                return "deployable=absent (treated as deployed)";
            }
            if (d.clips != null && moduleIndex == SunTrackingGhostInfo.NoClip)
                return "deployable=no-clip-of-its-own (treated as deployed)";
            d = TrackerClip(d, moduleIndex);
            return "deployable=present"
                + $" breakSubtreeHidden={d.breakSubtreeHidden}"
                + $" currentDeployed={d.currentDeployed}"
                + $" transitionActive={d.transitionActive}"
                + $" deployFraction={d.deployFraction.ToString("R", CultureInfo.InvariantCulture)}"
                + $" transforms={d.transforms?.Count ?? 0}";
        }

        /// <summary>
        /// The FULL sun-tracking decision for one tracker: the deployed gate AND the two aim-plane
        /// projections, in one string. The in-game cell pastes this straight into its failure
        /// message so a red names its own cause instead of listing candidates. Reads Transforms, so
        /// this is scene-side, not headless.
        /// </summary>
        internal static string DescribeSunTrackingState(
            GhostPlaybackState state, SunTrackingGhostInfo s)
        {
            if (s == null) return "tracker=null";
            string gate = "gate="
                + (IsDeployablePoseFullyDeployedForTracker(state, s) ? "open" : "closed")
                + " " + DescribeDeployableGateForPart(state, s.partPersistentId, s.moduleIndex);

            Transform pivot = s.pivotTransform;
            if (pivot == null) return gate + " pivot=null";

            CelestialBody target = ResolveTrackingBody(state, s.target);
            if (target == null) return gate + $" target={s.target} absent";

            Quaternion parentRotation =
                pivot.parent != null ? pivot.parent.rotation : Quaternion.identity;
            Quaternion neutralWorld = parentRotation * MirroredTurn(s.neutralRotation, s.parentSigns);
            Vector3 axisWorld = neutralWorld * ResolveSunTrackingAxisLocal(s.axisLocal);
            Vector3 referenceForward = neutralWorld * ResolveSunTrackingReferenceLocal(s.axisLocal);
            Vector3 toSun = (Vector3)(target.position - (Vector3d)pivot.position);

            bool resolved = TryComputeAimAngleDegrees(
                toSun, axisWorld, referenceForward,
                out float aim, out float targetPerp, out float referencePerp);

            return gate
                + $" aimResolved={resolved}"
                + $" aim={aim.ToString("R", CultureInfo.InvariantCulture)}"
                + $" targetPerp={targetPerp.ToString("R", CultureInfo.InvariantCulture)}"
                + $" referencePerp={referencePerp.ToString("R", CultureInfo.InvariantCulture)}"
                + $" currentAngle={s.currentAngleDegrees.ToString("R", CultureInfo.InvariantCulture)}"
                + $" hasAimed={s.hasAimed}";
        }

        /// <summary>True when any engine module on the part is currently commanded above zero.</summary>
        private static bool IsAnyEnginePowerOnPart(GhostPlaybackState state, uint partPersistentId)
        {
            if (state?.engineInfos == null) return false;
            foreach (var kvp in state.engineInfos)
            {
                EngineGhostInfo info = kvp.Value;
                if (info != null && info.partPersistentId == partPersistentId && info.currentPower > 0f)
                    return true;
            }
            return false;
        }

        /// <summary>Pure: the clip that gates a tracker. On a part with several deployables its own
        /// module's; the first one's where that was not built.</summary>
        private static DeployableGhostInfo TrackerClip(DeployableGhostInfo primary, int moduleIndex)
            => SelectDeployableClip(primary, moduleIndex) ?? primary;

        /// <summary>True when the tracker's deployable clip is actually RUNNING this frame.</summary>
        internal static bool IsDeployableTransitionRunningForTracker(
            GhostPlaybackState state, SunTrackingGhostInfo tracker)
        {
            if (state?.deployableInfos == null) return false;
            return state.deployableInfos.TryGetValue(tracker.partPersistentId, out DeployableGhostInfo d)
                && d != null && TrackerClip(d, tracker.moduleIndex).transitionActive;
        }

        /// <summary>
        /// True when the surface's deployable clip is deployed or mid-transition, i.e. S2 owns its
        /// transforms this frame. A part with several clips answers for the surface's own; a surface
        /// with no clip there, and a part with one clip, answer for the part's.
        /// </summary>
        internal static bool IsDeployablePoseHeldForSurface(
            GhostPlaybackState state, uint partPersistentId, int moduleIndex)
        {
            if (state?.deployableInfos == null) return false;
            if (!state.deployableInfos.TryGetValue(partPersistentId, out DeployableGhostInfo d) || d == null)
                return false;
            d = SelectDeployableClip(d, moduleIndex) ?? d;
            return d.transitionActive || d.currentDeployed;
        }

        /// <summary>
        /// True when the tracker may turn: its own panel fully deployed with nothing animating it. A
        /// part with NO deployable family at all counts as deployed — a fixed tracking panel has no
        /// stow pose to be caught in.
        /// </summary>
        internal static bool IsDeployablePoseFullyDeployedForTracker(
            GhostPlaybackState state, SunTrackingGhostInfo tracker)
        {
            if (state?.deployableInfos == null) return true;
            if (!state.deployableInfos.TryGetValue(tracker.partPersistentId, out DeployableGhostInfo d) || d == null)
                return true;
            // Beside another deployable's clip, a tracker without one of its own is always out.
            if (d.clips != null && tracker.moduleIndex == SunTrackingGhostInfo.NoClip) return !d.breakSubtreeHidden;
            d = TrackerClip(d, tracker.moduleIndex);
            // S6: a BROKEN panel closes the gate. The pivot may still carry a fully-deployed pose
            // from before the break (the recorder does not retract it - that is rule 1), so without
            // this the ghost would slew the pivot of a panel it has just hidden toward the Sun for
            // the rest of the recording.
            //
            // SCOPE, stated precisely because the obvious stronger claim is false: this closes the
            // gate for any part that HAS a DeployableGhostInfo, including one whose break transform
            // did not resolve (ApplyDeployableBrokenState still sets the flag). It does NOT cover a
            // part with no info at all - the TryGetValue miss above answers "treated as deployed" -
            // but that combination needs a part with no deploy animation AND an unresolvable break
            // transform AND isTracking, which no stock part is: every tracking panel has a deploy
            // animation, so it always has an info.
            if (d.breakSubtreeHidden) return false;
            return d.currentDeployed && !d.transitionActive && d.deployFraction >= 1f - 1e-4f;
        }

        /// <summary>
        /// Resolves the ghost's current body through the same name-keyed cache the audio, wheel and
        /// watch-camera paths use (a string compare on a steady frame; a Find only on an SOI change).
        /// </summary>
        internal static CelestialBody ResolveCachedGhostBody(GhostPlaybackState state)
        {
            if (state == null) return null;
            string bodyName = state.lastInterpolatedBodyName;
            if (string.IsNullOrEmpty(bodyName)) return null;

            if (state.cachedAudioBody == null || state.cachedAudioBodyName != bodyName)
            {
                state.cachedAudioBody = FlightGlobals.Bodies?.Find(b => b.name == bodyName);
                state.cachedAudioBodyName = bodyName;
            }
            return state.cachedAudioBody;
        }

        private static bool IsGhostInAtmosphere(GhostPlaybackState state)
        {
            CelestialBody body = ResolveCachedGhostBody(state);
            if (body == null || !body.atmosphere) return false;
            double altitude = state.lastInterpolatedAltitude;
            if (double.IsNaN(altitude) || double.IsInfinity(altitude)) return false;
            return altitude < body.atmosphereDepth;
        }

        #endregion
    }
}
