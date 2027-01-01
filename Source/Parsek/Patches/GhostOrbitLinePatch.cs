using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Parsek.Display;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Prevents KSP from destroying ghost ProtoVessels due to on-rails atmospheric
    /// pressure. Ghost ProtoVessels orbit through the atmosphere (e.g., deorbit orbit
    /// with sub-surface periapsis). KSP's Vessel.CheckKill() destroys on-rails vessels
    /// at > 1 kPa pressure. If the PlanetariumCamera is focused on the ghost, Die()
    /// nulls the camera target → cascade of NullRefs → planet disappears.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), "CheckKill")]
    internal static class GhostCheckKillPatch
    {
        static bool Prefix(Vessel __instance)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                if (GhostMapPresence.IsGhostOrDroneVessel(__instance.persistentId))
                    return false; // skip CheckKill entirely for ghost vessels and the far-watch drone
                return true;
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.VesselPatches, frameCostT0);
            }
        }
    }

    /// <summary>
    /// Drives a ghost vessel's OrbitDriver to the loop-mapped recorded sample clock
    /// (<c>effUT = liveUT - shift</c>) every physics frame, instead of letting stock propagate
    /// it at the LIVE Planetarium clock. This fixes the frozen-icon-on-short-arc bug: under time
    /// warp (or any loop where the recorded sample clock runs faster than live), stock's live-UT
    /// propagation only lands the right phase at each rate-limited reseed and stalls the icon on a
    /// near-fixed anomaly in between, so the marker freezes on short orbital arcs and teleports at
    /// segment seams while the drawn orbit line stays correct. Driving at <c>effUT</c> makes the
    /// icon a continuous function of (orbit elements, effUT), so it glides in lockstep with the
    /// arc line (which GhostOrbitArcPatch evaluates at the same <c>effUT</c>), with no freeze and
    /// no seam teleport, in both the flight map and the Tracking Station (the patch is keyed only
    /// on IsGhostMapVessel, no scene check).
    ///
    /// It patches the internal <c>updateFromParameters(bool)</c> overload (the one that actually
    /// sets the position) and returns <c>false</c> so stock does NOT re-propagate at live UT and
    /// overwrite us. The parameterless overload that stock's per-FixedUpdate UpdateOrbit() calls
    /// forwards to this one with <c>setPosition: true</c>, so we own every per-frame placement for
    /// ghost map vessels. The body replicates stock OrbitDriver.updateFromParameters(bool)
    /// verbatim (UpdateFromUT → pos/vel → Swizzle → NaN guard → SetPosition with the
    /// driverTransform.rotation * localCoM offset); any null / NaN / hyperbolic / degenerate case
    /// bails (returns true) so stock keeps its existing behavior.
    ///
    /// #212b underground suppression is preserved in effUT space: when <c>effUT</c> is genuinely
    /// past / before the recorded window or off the visible (above-ground) arc, the driver is
    /// clamped to the nearest recorded endpoint and the pid is added to ghostsWithSuppressedIcon
    /// so the below-atmosphere custom-icon handoff still works and the icon never goes underground.
    /// </summary>
    [HarmonyPatch(typeof(OrbitDriver), "updateFromParameters", new[] { typeof(bool) })]
    internal static class GhostOrbitIconDrivePatch
    {
        /// <summary>
        /// Pure: which recorded-clock UT should the OrbitDriver be propagated at this frame, and
        /// is the icon suppressed? The stored arc bounds are in the LIVE frame
        /// (<paramref name="startUTShifted"/> / <paramref name="endUTShifted"/>), so the live-clock
        /// past/before-window checks use them directly; the returned <c>DriveUT</c> is in the
        /// RECORDED frame (effUT space) because the OrbitDriver is now seeded with the raw recorded
        /// epoch. <paramref name="onArc"/> is the orbit-dependent visible-arc result computed by the
        /// caller (true when the orbit is degenerate / full-period, matching IsOnOrbitalArc).
        /// </summary>
        internal static IconDriveDecision ResolveIconDriveDecision(
            double liveUT,
            double startUTShifted,
            double endUTShifted,
            double shift,
            bool onArc,
            bool loiterCircleActive,
            double loiterCircleEffUT)
        {
            // Past the recorded window → normally clamp to the last recorded position (raw end UT) and
            // suppress (the icon freezes at the recorded endpoint). Step-2 part-2 loiter-circle override:
            // for the re-aim descent-trigger DESTINATION transfer member whose live clock has swept past
            // the applied parking-conic segment during the captureShift loiter hold, the caller resolves
            // a WRAPPED recorded-frame head (ClampTransferMemberHeadToLoiterGap, in [P-Tpark, P) inside
            // the parking conic) and asks us to CIRCLE the parking conic (drive at that wrapped effUT,
            // NOT suppressed) instead of freezing at the deorbit point. loiterCircleActive is false for
            // every other member / non-re-aim unit / normal ended recording, so this is byte-identical
            // to the prior past-window freeze in every non-gap case (pinned by
            // ResolveIconDriveDecision_LoiterCircleInactive_PastWindowUnchanged).
            if (liveUT > endUTShifted)
            {
                if (loiterCircleActive)
                    return new IconDriveDecision(
                        loiterCircleEffUT, suppressed: false, reason: "loiter-circle");
                return new IconDriveDecision(
                    GhostMapPresence.MapLiveUTToEffUT(endUTShifted, shift), suppressed: true,
                    reason: "past-window");
            }
            // Before the recorded window → clamp to the first recorded position (raw start UT).
            if (liveUT < startUTShifted)
                return new IconDriveDecision(
                    GhostMapPresence.MapLiveUTToEffUT(startUTShifted, shift), suppressed: true,
                    reason: "before-window");
            // Within the window but off the visible (above-ground) arc → caller clamps to the
            // nearest endpoint in orbital-time space (needs the Orbit), so signal off-arc here.
            if (!onArc)
                return new IconDriveDecision(
                    driveUT: double.NaN, suppressed: true, reason: "off-arc");
            // On the visible arc → drive at the loop-mapped effUT so the icon glides.
            return new IconDriveDecision(
                GhostMapPresence.MapLiveUTToEffUT(liveUT, shift), suppressed: false,
                reason: "on-arc-drive");
        }

        /// <summary>
        /// PURE: in the no-bounds early-return branch (a director-tracked ghost whose segment-drive
        /// bounds were just cleared at a loiter/transfer -> burn state-vector reseed), should the
        /// proto icon be SUPPRESSED this frame? True when the Director is tracking the ghost at all
        /// (<paramref name="directorTracking"/>): the legacy gap-glide reseeds a per-frame synthesized
        /// phantom eccentric orbit, and showing the icon on it (the terminal-visible branch in
        /// <see cref="GhostOrbitLinePatch"/>) is the residual burn-seam teleport. False otherwise
        /// (a non-director terminal-orbit ghost has shift 0 and a real full ellipse, so stock's
        /// live-UT propagation already glides the icon and it must NOT be suppressed).
        ///
        /// Split out from <see cref="Prefix"/> for two reasons: (1) it is the decision the Bug-3
        /// burn-seam instrumentation classifies the suppression-enter / un-suppress-exit transition
        /// from, and (2) the convention requires every decision method be unit-testable off the Unity
        /// runtime. Behaviour is byte-identical to the inline <c>if (IsDirectorTracking(...))</c> it
        /// replaced.
        /// </summary>
        internal static bool ShouldSuppressIconNoBounds(bool directorTracking) => directorTracking;

        /// <summary>Result of <see cref="ResolveIconDriveDecision"/>.</summary>
        internal readonly struct IconDriveDecision
        {
            internal readonly double DriveUT;
            internal readonly bool Suppressed;
            internal readonly string Reason;
            internal IconDriveDecision(double driveUT, bool suppressed, string reason)
            {
                DriveUT = driveUT;
                Suppressed = suppressed;
                Reason = reason;
            }
        }

        // Bug A director-path CoMD re-snap counter: cumulative count of per-frame icon-drive CoMD
        // refreshes (the v.CoMD = refBody.position + pos write in the SetPosition block below). A warp
        // playtest must show refreshed>0 (the no-op trap guard, PR-#885 lesson) alongside a collapse in
        // director-drive icon-off-orbit / icon-teleport anomalies. Cumulative; reset only for testing.
        internal static long directorIconCoMDRefreshCount;

        internal static void ResetDirectorIconCoMDRefreshCountForTesting()
        {
            directorIconCoMDRefreshCount = 0L;
        }

        // The Prefix below runs per ghost per FixedUpdate. Its keyed log lines cache their composed
        // keys per pid (dropped with the ghost's other log keys in
        // GhostMapPresence.ForgetGhostPidLogKeys) and build their text from a state struct only when
        // the line is written, so a frame that writes nothing formats nothing.
        internal static readonly LogKeyCache<uint> TracedSuppressLogKeys = new LogKeyCache<uint>(
            "GhostOrbitIcon", p => "traced-suppress-" + p.ToString(CultureInfo.InvariantCulture));
        internal static readonly LogKeyCache<uint> IconFlipLogKeys = new LogKeyCache<uint>(
            "GhostOrbitIcon", p => "icon-flip-" + p.ToString(CultureInfo.InvariantCulture));
        internal static readonly LogKeyCache<uint> IconDriveLogKeys = new LogKeyCache<uint>(
            "GhostOrbitIcon", p => "drive-" + p.ToString(CultureInfo.InvariantCulture));
        internal static readonly LogKeyCache<uint> DirectorDriveLogKeys = new LogKeyCache<uint>(
            "MapRender", p => "8a-drive-" + p.ToString(CultureInfo.InvariantCulture));
        internal static readonly LogKeyCache<uint> LoiterCircleLogKeys = new LogKeyCache<uint>(
            "GhostOrbitIcon", p => "loiter-circle-" + p.ToString(CultureInfo.InvariantCulture));

        internal readonly struct PidFrame
        {
            internal readonly uint Pid;
            internal readonly int Frame;

            internal PidFrame(uint pid, int frame)
            {
                Pid = pid;
                Frame = frame;
            }
        }

        internal struct IconDriveLine
        {
            public uint Pid;
            public bool Suppressed;
            public string Reason;
            public double CurrentUT;
            public double DriveUT;
            public double Shift;
            public double StartUT;
            public double EndUT;
            public GameScenes Scene;
        }

        internal struct DirectorDriveLine
        {
            public uint Pid;
            public bool Fresh;
            public bool Active;
            public int Frame;
            public double LiveDriveUT;
            public double DriveUT;
            public double Shift;
            public double EpochPlusShift;
            public string SeedBody;
        }

        internal struct LoiterCircleLine
        {
            public uint Pid;
            public int Member;
            public double RawEffUT;
            public double WrappedEffUT;
            public double ParkingConicEndUT;
            public double LoiterPeriodSeconds;
            public GameScenes Scene;
        }

        internal static readonly Func<LoiterCircleLine, string> LoiterCircleFormatter = l => string.Format(
            CultureInfo.InvariantCulture,
            "Proto loiter-circle pid={0} member={1} rawEffUT={2:F1} wrappedEffUT={3:F1} "
            + "parkingConicEnd={4:F1} Tpark={5:F1} (icon circles parking conic instead "
            + "of freezing at deorbit point) scene={6}",
            l.Pid, l.Member, l.RawEffUT, l.WrappedEffUT, l.ParkingConicEndUT,
            l.LoiterPeriodSeconds, l.Scene);

        internal static readonly string DirectorCoMDRefreshSummaryKey =
            ParsekLog.ComposeKey("GhostOrbitIcon", "director-comd-refresh-summary");

        internal static readonly Func<long, string> DirectorCoMDRefreshSummaryFormatter = count => string.Format(
            CultureInfo.InvariantCulture,
            "Director icon CoMD re-snap summary: refreshed={0} (cached CoMD set to "
            + "refBody.position + orbitDriver.pos after the per-frame drive so GetWorldPos3D "
            + "rides its line)",
            count);

        internal static readonly Func<PidFrame, string> TracedSuppressFormatter = l => string.Format(
            CultureInfo.InvariantCulture,
            "Director TracedPath suppress pid={0} frame={1} (polyline owns the leg, proto icon hidden)",
            l.Pid, l.Frame);

        internal static readonly Func<IconDriveLine, string> IconFlipFormatter = l => string.Format(
            CultureInfo.InvariantCulture,
            "Icon source flip pid={0} suppressed={1} reason={2} liveUT={3:F1} driveUT={4:F1} " +
            "shift={5:F1} window=[{6:F1},{7:F1}] scene={8}",
            l.Pid, l.Suppressed, l.Reason, l.CurrentUT, l.DriveUT, l.Shift,
            l.StartUT, l.EndUT, l.Scene);

        internal static readonly Func<IconDriveLine, string> IconDriveFormatter = l => string.Format(
            CultureInfo.InvariantCulture,
            "Icon drive pid={0} reason={1} liveUT={2:F1} effUT/driveUT={3:F1} shift={4:F1} " +
            "bounds=[{5:F1},{6:F1}] suppressed={7} scene={8}",
            l.Pid, l.Reason, l.CurrentUT, l.DriveUT, l.Shift,
            l.StartUT, l.EndUT, l.Suppressed, l.Scene);

        internal static readonly Func<DirectorDriveLine, string> DirectorDriveFormatter = l => string.Format(
            CultureInfo.InvariantCulture,
            "8a director-drive pid={0} fresh={1} active={2} curFrame={3} liveDriveUT={4:F1} " +
            "effDriveUT={5:F1} shift={6:F1} epoch+shift={7:F1} seedBody={8}",
            l.Pid, l.Fresh, l.Active, l.Frame, l.LiveDriveUT, l.DriveUT, l.Shift,
            l.EpochPlusShift, l.SeedBody ?? "-");

        // Runs inside stock's per-vessel orbit update, every physics tick: timed as the FrameProbe's
        // icon drive section (one bool read while no probe window is open).
        static bool Prefix(OrbitDriver __instance, bool setPosition, ref double ___updateUT)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                return PrefixCore(__instance, setPosition, ref ___updateUT);
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.IconDrive, frameCostT0);
            }
        }

        private static bool PrefixCore(OrbitDriver __instance, bool setPosition, ref double ___updateUT)
        {
            if (__instance == null || __instance.vessel == null) return true;

            uint pid = __instance.vessel.persistentId;
            if (!GhostMapPresence.IsGhostMapVessel(pid)) return true;

            // Ghost map drivers are forward vessel drivers (reverse == false, vessel != null checked
            // above). This patch replicates only stock's "!reverse && vessel != null" SetPosition branch;
            // defer the reverse == true case to stock unchanged (the vessel == null / celestial-body-only
            // branch is already deferred by the null-vessel guard above).
            if (__instance.reverse) return true;

            // Map icons step 6: a ghost the placement pass placed (a Placed frame) keeps that pose on
            // every physics tick until the next pass, so stock never propagates its orbit here.
            if (GhostIconPlacedWriter.TryReapplyPlaced(__instance, pid, setPosition, ref ___updateUT))
                return false;

            // Director TracedPath suppression (unconditional since 8e S4; Phase 5b re-routed it onto the
            // single intent-sourced selector IsTracedPathOwnedThisFrame - the legacy side-channel was
            // deleted): when the spine's active segment for this ghost is a non-orbital leg (ascent /
            // burn / descent), the polyline owns it and the stock proto icon must be HIDDEN. Assert it
            // HERE, before the no-bounds early-return below: during an escape-burn gap there are no
            // segment bounds, so the legacy path falls through to stock, which propagates the gap-glide's
            // per-frame synthesized eccentric orbit at the live clock and teleports the icon across it
            // (the s15 burn-seam teleport). Adding the pid to ghostsWithSuppressedIcon makes the marker
            // pass draw the non-proto polyline indicator instead; the line Postfix kills
            // drawIcons/line.active. Return true so stock keeps the driver's position (harmless - the
            // icon is not drawn). Recomputed per frame, so the icon re-shows cleanly when the next
            // StockConic segment (the hyperbolic) starts.
            int frame = Time.frameCount;
            if (Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, frame))
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimitedComposed("GhostOrbitIcon", TracedSuppressLogKeys.Get(pid),
                        new PidFrame(pid, frame), TracedSuppressFormatter, 1.0);
                // Bug 3 burn-seam instrumentation: the Director-traced suppress path is THE branch the
                // headline burn-seam teleport (rec 04177024, pid 413625158) traverses - the captured
                // KSP.log shows the stale window logging only "Director TracedPath suppress", never the
                // no-bounds branch below (which the icon-drive Prefix never reaches because this early
                // return pre-empts it). Stamp the suppression-ENTER here so the un-suppress EXIT (the
                // snap) fires correctly when the next frame re-establishes a StockConic drive below.
                EmitIconSuppressTransition(__instance, pid, suppressedThisFrame: true, currentUT: Planetarium.GetUniversalTime());
                return DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, "traced-suppress");
            }

            Orbit orbit = __instance.orbit;
            // Missing / degenerate orbit → let stock handle it unchanged. Hyperbolic is NOT deferred:
            // the ghost orbit is seeded at the RAW recorded epoch (no shift baked in), so deferring a
            // hyperbolic escape to stock would propagate the OPEN trajectory at the LIVE clock (far
            // past the recorded escape, since liveUT = effUT + shift with a huge shift), flinging the
            // icon billions of metres out into deep space - the "icon not rendered on the hyperbolic
            // escape" regression. We drive it at effUT like the elliptical case so it tracks the
            // recorded escape arc within its segment window. (A hyperbolic period is +Infinity, which
            // passes the period<=0 degeneracy guard; NaN/zero periods still defer.)
            if (orbit == null || double.IsNaN(orbit.period) || orbit.period <= 0.0)
                return DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, "degenerate-orbit");
            // ecc==1 (exactly parabolic) counts as hyperbolic here so the icon still drives it
            // (deferring an open orbit to stock flings the icon out, per the comment above); the
            // arc-clip LINE instead defers exactly-parabolic to stock (its sampler returns the origin
            // for ecc==1). The split is moot in practice: KSP never produces an exactly-parabolic orbit.
            bool hyperbolic = orbit.eccentricity >= 1.0;

            double currentUT = Planetarium.GetUniversalTime();
            // No recorded arc bounds (terminal-orbit ghost): let stock propagate at live UT. These
            // ghosts have shift 0 and a full ellipse, so live == effUT and the icon already glides.
            if (!GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                    pid, currentUT, out double startUT, out double endUT))
            {
                // No-bounds leak (gated): at a loiter->burn transition the legacy gap-glide reseeds the
                // orbit to a per-frame synthesized eccentric orbit AND clears the segment bounds before
                // the chain switches to TracedPath. Without bounds, stock would propagate that phantom
                // orbit at the live clock and the line Postfix's terminal-visible branch would show the
                // icon on it (the residual teleport). If the Director is tracking this ghost at all,
                // suppress the proto icon so the marker pass draws the polyline instead; the icon re-shows
                // once the Director re-establishes a StockConic drive (the hyperbolic).
                bool directorTracking =
                    Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(pid, Time.frameCount);
                bool suppressNoBounds =
                    GhostOrbitIconDrivePatch.ShouldSuppressIconNoBounds(directorTracking);
                if (suppressNoBounds)
                    GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);

                // Bug 3 burn-seam instrumentation (observability only, never feeds a decision): record
                // the suppression-ENTER and un-suppress-EXIT boundary frames with the proto worldPos so
                // the next playtest log shows, from one grep, the stale-window length and the snap
                // magnitude at the un-suppress (the headline "icon teleported for one frame at a burn"
                // symptom is this segment -> state-vector seam suppression-exit, NOT the doc's
                // warp-reseed-lag). The behavioral continuity fix is gated on this read; see
                // docs/dev/todo-and-known-bugs.md. This is the alternate suppress path; the Director-
                // traced early-return above carries the same instrumentation for the path the headline
                // event actually takes.
                EmitIconSuppressTransition(__instance, pid, suppressNoBounds, currentUT);

                return DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, "no-bounds");
            }
            else
            {
                // Found segment bounds this frame. If this pid was icon-suppressed (Director-traced or
                // no-bounds) on the immediately-preceding frame, this is the un-suppress EXIT (the
                // StockConic / hyperbolic drive re-established) — log the snap-side boundary too. The
                // cheap O(1) last-frame check inside short-circuits to None (no work) for the steady-
                // state never-suppressed ghost, so this adds only one dict lookup per driven ghost per
                // frame.
                EmitIconSuppressTransition(__instance, pid, suppressedThisFrame: false, currentUT: currentUT);
            }

            double shift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            // A hyperbolic escape segment covers a single OUTWARD pass with no below-ground arc, so the
            // icon is on the visible arc whenever the loop clock is within the segment window; the
            // period-based above-ground arc test is meaningless for an open orbit (period is infinite),
            // so treat hyperbolic as always-on-arc and let the window past/before clamp + suppress.
            bool onArc = hyperbolic
                || GhostOrbitArcCheck.IsOnOrbitalArc(orbit, startUT, endUT, currentUT);

            // Step-2 part-2 (loiter-circle): when the live clock has run PAST this proto's applied
            // parking-conic segment (the freeze symptom), ResolveIconDriveDecision would past-window-
            // freeze the icon at ParkingConicEnd (run-4: pid 10389808 frozen at driveUT=2567681308.9).
            // For the re-aim descent-trigger DESTINATION transfer member in the captureShift loiter gap,
            // instead WRAP the drive head into the last recorded parking period [P-Tpark, P) so the proto
            // icon CIRCLES the parking conic in lockstep with the marker (which already wraps via
            // ClampTransferMemberHeadToLoiterGap in ResolveTrackingStationSampleUT). This is computed
            // independently of the reseed-pass loiter-gap clamp, which can MISS (run-4: clamp fired 0x
            // because the reseed sampled effUT < ParkingConicEnd while warp carried THIS clock past it).
            // Gated on IsDescentTransferMemberInLoiterGap so every other member / non-re-aim unit / ended
            // recording stays on the byte-identical past-window freeze. Reading the LIVE engine loopUnits
            // (not a cached field) is the same set the reseed/resolver use and avoids the stale-set
            // hazard; null Instance/Engine (scene transition / TS scene) -> Empty -> byte-identical-off.
            bool loiterCircleActive = false;
            double loiterCircleEffUT = double.NaN;
            {
                int rec = GhostMapPresence.FindRecordingIndexByVesselPid(pid);
                if (rec >= 0)
                {
                    GhostPlaybackLogic.LoopUnitSet loopUnits =
                        ParsekFlight.Instance?.Engine?.CurrentLoopUnits
                        ?? GhostPlaybackLogic.LoopUnitSet.Empty;
                    if (loopUnits.TryGetUnitForMember(rec, out GhostPlaybackLogic.LoopUnit loiterUnit))
                    {
                        double rawEffUT = GhostMapPresence.MapLiveUTToEffUT(currentUT, shift);
                        long loiterCycle = GhostPlaybackLogic.ResolveDescentShiftCycleAt(loiterUnit, currentUT);
                        if (GhostPlaybackLogic.IsDescentTransferMemberInLoiterGap(
                                loiterUnit, rec, rawEffUT, loiterCycle))
                        {
                            loiterCircleActive = true;
                            loiterCircleEffUT = GhostPlaybackLogic.ClampTransferMemberHeadToLoiterGap(
                                loiterUnit, rec, rawEffUT, loiterCycle);
                            if (ParsekLog.IsVerboseEnabled)
                            {
                                ParsekLog.VerboseRateLimitedComposed("GhostOrbitIcon",
                                    LoiterCircleLogKeys.Get(pid),
                                    new LoiterCircleLine
                                    {
                                        Pid = pid,
                                        Member = rec,
                                        RawEffUT = rawEffUT,
                                        WrappedEffUT = loiterCircleEffUT,
                                        ParkingConicEndUT = GhostPlaybackLogic.ResolveDescentParkingConicEndUT(
                                            loiterUnit, loiterCycle),
                                        LoiterPeriodSeconds = loiterUnit.LoiterPeriodSeconds,
                                        Scene = HighLogic.LoadedScene,
                                    },
                                    LoiterCircleFormatter, 1.0);
                            }
                        }
                    }
                }
            }

            var decision = ResolveIconDriveDecision(
                currentUT, startUT, endUT, shift, onArc, loiterCircleActive, loiterCircleEffUT);

            double driveUT = decision.DriveUT;
            // The LIVE-frame UT the icon should be placed at this frame (currentUT on-arc; the live
            // window/arc bound when clamped). The director-drive path below bakes the loop shift into
            // the orbit epoch and propagates at THIS live UT (KSP re-derives a packed ghost's icon
            // world position at the live clock, so the legacy effUT propagation never reaches the icon);
            // the legacy path keeps using the effUT driveUT above.
            double liveDriveUT;
            switch (decision.Reason)
            {
                case "past-window": liveDriveUT = endUT; break;
                case "before-window": liveDriveUT = startUT; break;
                // Loiter-circle: the drive head is the WRAPPED recorded-frame effUT; the director-drive
                // epoch-bake propagates at the LIVE clock, so map the wrapped recorded head back to live
                // (liveDriveUT = loiterCircleEffUT + shift) so the proto icon circles in the live frame.
                case "loiter-circle": liveDriveUT = GhostMapPresence.MapLiveUTToEffUT(loiterCircleEffUT, -shift); break;
                default: liveDriveUT = currentUT; break; // on-arc-drive (off-arc overwrites below)
            }
            if (decision.Reason == "off-arc")
            {
                // Off the visible (above-ground) arc — clamp to the nearest arc endpoint in
                // orbital-time space, then map that live-frame endpoint back to the recorded clock.
                double period = orbit.period;
                double obtNow = ((orbit.getObtAtUT(currentUT) % period) + period) % period;
                double obtStart = ((orbit.getObtAtUT(startUT) % period) + period) % period;
                double obtEnd = ((orbit.getObtAtUT(endUT) % period) + period) % period;
                double distToStart, distToEnd;
                if (obtStart <= obtEnd)
                {
                    distToStart = (obtStart - obtNow + period) % period;
                    distToEnd = (obtNow - obtEnd + period) % period;
                }
                else
                {
                    distToStart = (obtNow <= obtStart) ? (obtStart - obtNow) : (obtStart + period - obtNow);
                    distToEnd = (obtNow >= obtEnd) ? (obtNow - obtEnd) : (obtNow + period - obtEnd);
                }
                double clampUTShifted = (distToEnd <= distToStart) ? endUT : startUT;
                driveUT = GhostMapPresence.MapLiveUTToEffUT(clampUTShifted, shift);
                liveDriveUT = clampUTShifted;
            }

            if (decision.Suppressed)
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
            else
                GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);

            // Re-aim descent flicker observability: capture EVERY icon-source flip as a discrete on-change
            // event (NOT rate-limited), so a sub-second proto<->orbit-segment thrash on the descent-trigger
            // transfer member - the symptom the rate-limited "Icon drive" line below drops at ~1/sec - shows
            // up as one line per ACTUAL flip. Keyed per pid by the suppressed bool, so a stable icon source
            // emits nothing after the first frame; only the flip frames cost a string build. The descent
            // clamp (GhostPlaybackLogic.ResolveTrackingStationSampleUT) should collapse these flips to zero
            // for the clamped transfer member - this line is the proof.
            if (ParsekLog.IsVerboseEnabled)
            {
                var driveLine = new IconDriveLine
                {
                    Pid = pid,
                    Suppressed = decision.Suppressed,
                    Reason = decision.Reason,
                    CurrentUT = currentUT,
                    DriveUT = driveUT,
                    Shift = shift,
                    StartUT = startUT,
                    EndUT = endUT,
                    Scene = HighLogic.LoadedScene,
                };
                ParsekLog.VerboseOnChangeComposed("GhostOrbitIcon",
                    IconFlipLogKeys.Get(pid),
                    decision.Suppressed ? "S" : "V",
                    driveLine,
                    IconFlipFormatter);

                ParsekLog.VerboseRateLimitedComposed("GhostOrbitIcon", IconDriveLogKeys.Get(pid),
                    driveLine, IconDriveFormatter, 1.0);
            }

            // Phase 8a director-drive (unconditional since 8e S4 dropped the director-drive gate): the
            // NEW render pipeline owns this StockConic icon by baking the loop shift into the orbit
            // EPOCH and propagating at the LIVE clock - the only place a packed ghost's icon world
            // position actually resolves (KSP rebuilds CoMD = referenceBody.position + orbitDriver.pos
            // by re-propagating the orbit at the live Planetarium clock every FixedUpdate, discarding the
            // legacy effUT drive). With the shift in the epoch, that live re-propagation lands on the
            // recorded phase, so the icon rides the SAME orbit the line is drawn from - the looped
            // re-aim icon-rotated-off-its-line fix. Re-seeded every frame (this Prefix fires per
            // FixedUpdate), so there is no rate-limited-reseed stall. No fresh seed (gate off, shadow not
            // producing one, or a non-StockConic segment) -> the legacy effUT drive runs unchanged.
            // Bodies match for the v1 same-body case; an SOI-mismatched seed body falls back to the
            // driver's reference body.
            // With no fresh seed the orbit's own epoch says which clock it is on.
            double propagateUT = GhostMapPresence.ResolveUnseededPropagateUT(
                pid, orbit.epoch, driveUT, liveDriveUT);
            bool directorDriveActive = false;
            // 8e S4: the director-drive gate was dropped, so this block is UNCONDITIONAL (the Director
            // pipeline always drives). The legacy effUT floor inside (the !directorDriveActive paths) is
            // the 8f floor mechanism and is KEPT intact.
            {
                bool fresh = Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, Time.frameCount, out OrbitSegment dirSeg, out string dirBody);
                if (fresh)
                {
                    // Resolve the seed's own frame body. Gate director-drive on it resolving (no
                    // referenceBody fallback) so this matches ShadowRenderDriver.IsDirectorDriveActive
                    // EXACTLY - the arc-clip + probe read that predicate, so sharing the condition prevents
                    // a one-frame icon(effUT)/line(live-bounds) split on a degenerate unresolvable body. A
                    // real recorded body name always resolves, so normal play is unchanged.
                    CelestialBody seedBody = FlightGlobals.GetBodyByName(dirBody);
                    if (seedBody != null)
                    {
                        // Bake epoch += shift, propagate at the live drive UT. This IS the icon's final
                        // resolved phase (the live re-propagation reuses these elements + the live clock).
                        // A looped ground-ending predicted tail is seeded turned with the planet (R4b);
                        // the stored seed stays raw for the identity reads.
                        OrbitSegment drawnSeg = GhostMapPresence.TurnDisplayedSegmentForGhost(
                            pid, dirSeg, shift, seedBody, "director-drive");
                        Parsek.MapRender.StockConicTreatment.SeedAndDriveLive(
                            orbit, drawnSeg, seedBody, shift, liveDriveUT);
                        GhostMapPresence.MarkOrbitOnLiveClock(pid, orbit.epoch, shift);
                        propagateUT = liveDriveUT;
                        directorDriveActive = true;
                    }
                }
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimitedComposed("MapRender", DirectorDriveLogKeys.Get(pid),
                        new DirectorDriveLine
                        {
                            Pid = pid,
                            Fresh = fresh,
                            Active = directorDriveActive,
                            Frame = Time.frameCount,
                            LiveDriveUT = liveDriveUT,
                            DriveUT = driveUT,
                            Shift = shift,
                            EpochPlusShift = directorDriveActive ? dirSeg.epoch + shift : double.NaN,
                            SeedBody = dirBody,
                        },
                        DirectorDriveFormatter, 1.0);
            }

            // Replicate stock OrbitDriver.updateFromParameters(bool) verbatim, but propagate at the
            // recorded-clock driveUT (legacy) or the live-clock liveDriveUT (director-drive: the epoch
            // already carries the shift) instead of the raw live clock. Stock does updateUT = now then
            // UpdateFromUT(updateUT); we mirror that below by recording propagateUT (the UT we actually
            // propagate at) into the private updateUT field. (orbitdriver_decomp.cs:607-726.)
            orbit.UpdateFromUT(propagateUT);
            Vector3d pos = orbit.pos;
            Vector3d vel = orbit.vel;
            pos.Swizzle();
            vel.Swizzle();
            // Degenerate propagation: bail to stock's NaN handling (unload + destroy) WITHOUT
            // writing NaN into __instance.pos/vel first. The window clamp keeps driveUT inside the
            // recorded segment for both elliptical and hyperbolic orbits, so the propagation is
            // finite in the normal case; this guard catches any residual NaN (e.g. a degenerate
            // reseed) and bailing before the write keeps the driver state clean, matching stock's
            // contract that the destroy decision runs on a fresh re-propagation rather than on a
            // half-written effUT NaN.
            if (!IsFiniteVector(pos) || !IsFiniteVector(vel))
            {
                LogKeptLastPose(pid, "drive", propagateUT);
                return false;
            }
            // Keep the driver's recorded propagation time faithful to the position we set: stock sets
            // updateUT = now, we propagated at propagateUT (effUT legacy, or liveDriveUT under the
            // director-drive epoch-bake). updateUT is private, injected here via ___updateUT.
            ___updateUT = propagateUT;
            __instance.pos = pos;
            __instance.vel = vel;

            if (!setPosition)
                return false;

            Vessel v = __instance.vessel;
            CelestialBody refBody = __instance.referenceBody;
            if (v != null && refBody != null && __instance.driverTransform != null)
            {
                GhostHullMarker.PlaceTransform(v, __instance, refBody.position + pos);

                // Bug A director-path CoMD re-snap: GetWorldPos3D - and the map icon - read the cached
                // Vessel.CoMD, which VesselPrecalculate refreshes (CalculatePhysicsStats) on a different
                // schedule than this per-frame orbit re-propagation (UpdateOrbit -> this Prefix). On the
                // VesselPrecalculate.Update packed path CalculatePhysicsStats runs BEFORE UpdateOrbit, so
                // on the frames where it does NOT re-run after the drive the cached CoMD trails
                // orbitDriver.pos; at high warp that lag puts the icon up to ~158 deg off its own line
                // (the surviving director-drive icon-off-orbit / icon-teleport in the 2026-06-14_1642
                // capture, the facet the state-vector-path seam fix does NOT cover). The exact per-frame
                // ordering varies by VesselPrecalculate path (Update vs MainPhysics), so treat this write
                // as the empirically load-bearing fix (playtest: refreshed=5683, icon-off-orbit 26->8
                // with the two persistent offenders gone), not a claim that every frame lags - on a path
                // where CalculatePhysicsStats already re-runs after the drive it writes the same value
                // and this is a harmless no-op. The CoM belongs at exactly refBody.position + pos,
                // wherever the transform stands (GhostHullMarker puts it on the drawn hull), so write
                // CoMD to that point - identical to what CalculatePhysicsStats
                // writes for a packed orbiting ghost (CoMD = mainBody.position + orbitDriver.pos) - and
                // the icon rides its line THIS frame instead of next Update. One assignment, hot-path
                // cheap. Ghost-only (IsGhostMapVessel-guarded at the top), so it never touches a live
                // vessel's physics CoM.
                v.CoMD = refBody.position + pos;
                v.CoM = v.CoMD;
                directorIconCoMDRefreshCount++;

                // Record the exact UT the icon was just placed at (propagateUT: the legacy recorded-
                // clock effUT, an off-arc / window clamp, or the live-clock liveDriveUT under the
                // director epoch-bake) so MapRenderProbe's icon-off-orbit check compares its reference
                // conic against where the drive ACTUALLY positioned the icon THIS frame, instead of
                // independently re-deriving the clock via IsDirectorDriveActive. The drive (exec-order
                // 0) and the probe (exec-order 10000) evaluating that predicate separately let the
                // shadow's StockConic seed flip to "fresh" between them in one frame, so the probe
                // assumed the unshifted director phase while the icon was still at the legacy shifted
                // phase - the transient creation-frame / reseed icon-off-orbit false positive. pos is
                // orbit@propagateUT, so the recorded UT and the placed icon are exact by construction.
                // Only the probe consumes this, and the probe is gated on mapRenderTracing, so gate the
                // write the same way - normal (tracing-off) play pays nothing on this per-frame hot path.
                if (MapRenderTrace.IsEnabled)
                    GhostMapPresence.RecordIconDrivePropagateUT(pid, propagateUT, Time.frameCount);
            }

            // Shared-key proof-of-fire (no-op trap guard): a warp playtest must show refreshed>0 (the
            // per-frame CoMD re-snap engaged) and a collapse in director-drive icon-off-orbit anomalies.
            // Guarded by IsVerboseEnabled so the Format never runs on this hot path in normal
            // (verbose-off) play - the long++ above is then the only steady-state cost.
            // The key is composed once and the count travels as state, so a suppressed call (every
            // ghost but one per 5 s) builds no key, boxes no count and formats nothing.
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimitedComposed("GhostOrbitIcon", DirectorCoMDRefreshSummaryKey,
                    directorIconCoMDRefreshCount, DirectorCoMDRefreshSummaryFormatter, 5.0);

            // The per-frame icon-truth / icon-vs-line divergence / icon-jump diagnostics that used
            // to live here (PR #1003 follow-ups) were always-on, per-ghost, per-frame reads. They
            // are now subsumed by the gated MapRenderProbe (Tier-B body-orbit / line truth +
            // Tier-C icon-jump anomaly), behind the mapRenderTracing setting, so the steady-state
            // per-frame cost is gone from normal play. See docs/dev/design-map-ts-render-tracer.md.
            return false;
        }

        /// <summary>
        /// PURE: are all three components finite? A NaN or infinite propagation is never written into
        /// a ghost's driver.
        /// </summary>
        internal static bool IsFiniteVector(Vector3d v)
        {
            return !double.IsNaN(v.x) && !double.IsInfinity(v.x)
                && !double.IsNaN(v.y) && !double.IsInfinity(v.y)
                && !double.IsNaN(v.z) && !double.IsInfinity(v.z);
        }

        /// <summary>
        /// Stock's own propagation for a ghost, at the live clock, done here so stock never runs it:
        /// stock removes the driver of a vessel whose propagation is NaN ("had a NaN Orbit"), which
        /// for a ghost map vessel strands its icon. A missing orbit or a non-finite result keeps the
        /// driver's last position and logs; nothing else changes. Always returns false (skip stock).
        /// </summary>
        private static bool DriveAtLiveClock(
            OrbitDriver driver, uint pid, bool setPosition, ref double updateUT, string site)
        {
            double now = Planetarium.GetUniversalTime();
            Orbit orbit = driver.orbit;
            if (orbit == null)
            {
                LogKeptLastPose(pid, site + "-no-orbit", now);
                return false;
            }
            orbit.UpdateFromUT(now);
            Vector3d pos = orbit.pos;
            Vector3d vel = orbit.vel;
            pos.Swizzle();
            vel.Swizzle();
            if (!IsFiniteVector(pos) || !IsFiniteVector(vel))
            {
                LogKeptLastPose(pid, site, now);
                return false;
            }
            updateUT = now;
            driver.pos = pos;
            driver.vel = vel;
            if (!setPosition)
                return false;
            Vessel v = driver.vessel;
            CelestialBody refBody = driver.referenceBody;
            if (v != null && refBody != null && driver.driverTransform != null)
            {
                GhostHullMarker.PlaceTransform(v, driver, refBody.position + pos);
                v.CoMD = refBody.position + pos;
                v.CoM = v.CoMD;
            }
            return false;
        }

        private static void LogKeptLastPose(uint pid, string site, double ut)
        {
            ParsekLog.InfoRateLimited("GhostOrbitIcon",
                "kept-last-pose-" + site + "-" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Ghost orbit propagation not finite: pid={0} site={1} ut={2:F1} - kept the driver's last "
                    + "position instead of letting stock remove the orbit driver",
                    pid, site, ut),
                30.0);
        }

        /// <summary>
        /// Bug 3 burn-seam observability: classify and (on the ENTER / EXIT boundaries only) log this
        /// ghost pid's proto-icon suppression transition this frame, then update the per-pid last-frame
        /// stamp so the next frame can detect EXIT. Pure-observability: the result NEVER feeds a
        /// decision. Called from BOTH icon-suppress paths in <see cref="Prefix"/> - the Director-traced
        /// early-return (the path the headline burn-seam teleport actually traverses) and the no-bounds
        /// branch - plus the un-suppress side on the drive-path else branch, so the transition is
        /// classified regardless of which suppress branch opened the stale window. The two boundary
        /// frames carry the proto worldPos (raw + body-relative, matching the MapRenderProbe icon-jump
        /// convention) so the next playtest log shows, from one grep, the stale-window length and the
        /// un-suppress snap magnitude that IS the "icon teleported for one frame at a burn" symptom. The
        /// Sustain (continuing-suppressed) frames are not logged per-frame to avoid spam; the Enter line
        /// already pins the stale worldPos.
        /// </summary>
        private static void EmitIconSuppressTransition(
            OrbitDriver driver, uint pid, bool suppressedThisFrame, double currentUT)
        {
            int frame = Time.frameCount;
            int lastSuppressed = GhostMapPresence.ghostNoBoundsSuppressLastFrame.TryGetValue(pid, out int f)
                ? f
                : int.MinValue;
            GhostMapPresence.NoBoundsSuppressTransition transition =
                GhostMapPresence.ClassifyNoBoundsSuppressionTransition(
                    suppressedThisFrame, frame, lastSuppressed);

            // Maintain the stamp: set on suppressed frames, prune on the EXIT frame so a later run is a
            // clean ENTER again. (Sustain keeps extending the stamp.)
            if (suppressedThisFrame)
                GhostMapPresence.ghostNoBoundsSuppressLastFrame[pid] = frame;
            else if (transition == GhostMapPresence.NoBoundsSuppressTransition.Exit)
                GhostMapPresence.ghostNoBoundsSuppressLastFrame.Remove(pid);

            // Steady-state fast path: most driven ghosts are never no-bounds-suppressed, so the
            // transition is None and we return before any Unity read / string format.
            if (transition != GhostMapPresence.NoBoundsSuppressTransition.Enter
                && transition != GhostMapPresence.NoBoundsSuppressTransition.Exit)
                return;

            Vector3d worldPos = driver != null && driver.vessel != null
                ? driver.vessel.GetWorldPos3D()
                : Vector3d.zero;
            CelestialBody refBody = driver != null ? driver.referenceBody : null;
            Vector3d bodyRelPos = refBody != null
                ? worldPos - (Vector3d)refBody.position
                : worldPos;
            bool directorTracking =
                Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(pid, frame);

            // Key the rate limiter by TRANSITION so the EXIT (un-suppress snap) is never dropped by a
            // preceding ENTER within the rate window: at warp the stale window is often sub-second, so
            // a shared key would suppress the snap line the read needs. Each of {Enter, Exit} gets its
            // own ~1 s budget per pid, which is enough to capture the pairs without per-frame spam.
            ParsekLog.VerboseRateLimited("GhostOrbitIcon",
                "icon-suppress-" + transition + "-" + pid,
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Icon suppress {0} pid={1} frame={2} liveUT={3:F1} directorTracking={4} " +
                    "lastSuppressedFrame={5} worldPos=({6:F0},{7:F0},{8:F0}) bodyRelPos=({9:F0},{10:F0},{11:F0}) " +
                    "body={12} scene={13}",
                    transition, pid, frame, currentUT, directorTracking,
                    lastSuppressed == int.MinValue ? "none" : lastSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    worldPos.x, worldPos.y, worldPos.z,
                    bodyRelPos.x, bodyRelPos.y, bodyRelPos.z,
                    refBody != null ? refBody.name : "-", HighLogic.LoadedScene),
                1.0);
        }
    }

    /// <summary>
    /// Suppresses the orbit line for ghost map ProtoVessels below atmosphere.
    /// The orbit line is meaningless during atmospheric flight (drag makes Keplerian
    /// propagation diverge from recorded trajectory).
    ///
    /// Architecture: OrbitRendererBase.LateUpdate calls DrawOrbit() then DrawNodes().
    /// This postfix runs after both, suppressing the Vectrosity line for ghost vessels.
    /// Icon positioning is handled separately by GhostOrbitIconDrivePatch on OrbitDriver.
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "LateUpdate")]
    internal static class GhostOrbitLinePatch
    {
        private const string Tag = "GhostOrbitLine";

        // Phase 5a (migration plan section 7): the FIX-#26 orbit-line grace machinery
        // (OrbitLineGraceFrames / ShouldDeferOrbitLineHide / the OffReason* transient-reason consts /
        // the per-pid grace stamps in GhostMapPresence) was DELETED with the legacy line-visibility
        // decision cascade. It existed to debounce chatter between the legacy cascade's own transient
        // off reasons; the spine's decisions are already freshness-bridged (SeedFreshnessFrames) and
        // the Director TracedPath suppress was never graced. Locked by
        // GhostOrbitLineCascadeDeleteGateTests.

        /// <summary>
        /// Real-time grace window (seconds) during which the stock orbit icon is held
        /// suppressed after the trajectory polyline releases ownership of a non-orbital phase.
        /// Covers the worst-case lag between polyline release and the next seg-drive dispatcher
        /// tick (MapOrbitUpdateIntervalSec = 0.5s under load, plus the on-vessel apply jitter);
        /// 1.5s is comfortably above that. Once seg-drive applies, bounds return and the
        /// director / visible-body-frame branches engage with fresh bounds, so the icon shows
        /// on the correct mesh position naturally. Also read by ParsekFlightMapMarkers.DrawMapMarkers (the
        /// labeled marker prefers the trajectory-derived position through the same window).
        /// </summary>
        internal const float PolylineReleaseGraceSeconds = 1.5f;

        /// <summary>
        /// PURE (Layer B of the re-aim descent parking-conic render fix): should the
        /// <c>past-body-frame-end</c> branch HOLD the orbit line visible instead of retiring it? True IFF the
        /// ONLY reason to hide is that the LIVE currentUT is past the body-frame end (<paramref name="pastEnd"/>),
        /// NOT below-atmosphere and NOT before the body-frame start, AND a parking-conic line hold is active for
        /// this ghost (<paramref name="holdActive"/>, = TryGetParkingConicLineHold), AND there is a real finite
        /// ellipse to keep drawing (<paramref name="orbitFiniteElliptical"/>). The hold is PAST-END only: a
        /// below-atmosphere or before-start hide still retires (drag makes the conic meaningless; before-start the
        /// arc is not yet this member's). When <paramref name="holdActive"/> is false (every non-held ghost) this
        /// returns false, so the branch is byte-identical to the pre-fix retire. No Unity (xUnit-testable).
        /// </summary>
        internal static bool ShouldHoldParkingConicLine(
            bool pastEnd, bool belowAtmosphere, bool beforeStart, bool holdActive, bool orbitFiniteElliptical)
        {
            if (!holdActive || !orbitFiniteElliptical)
                return false;
            // Only a pure past-end hide is held; below-atmosphere and before-start always retire.
            return pastEnd && !belowAtmosphere && !beforeStart;
        }

        /// <summary>
        /// Pure: are the orbit elements finite and elliptical (eccentricity &lt; 1,
        /// period &gt; 0, both finite)? Only an elliptical arc has a meaningful
        /// shape to keep drawing (input to the parking-conic line hold above).
        /// </summary>
        internal static bool IsOrbitFiniteElliptical(Orbit orbit)
        {
            return orbit != null
                && !double.IsNaN(orbit.eccentricity)
                && !double.IsInfinity(orbit.eccentricity)
                && orbit.eccentricity < 1.0
                && !double.IsNaN(orbit.period)
                && !double.IsInfinity(orbit.period)
                && orbit.period > 0.0;
        }

        internal static string BuildGhostOrbitLineDecisionStateKey(
            bool lineActive,
            OrbitRendererBase.DrawIcons drawIcons,
            bool iconSuppressed,
            string reason,
            bool hasBounds,
            double startUT,
            double endUT)
        {
            string boundsKey = hasBounds
                ? string.Format(CultureInfo.InvariantCulture, "{0:F1}-{1:F1}", startUT, endUT)
                : "none";
            return string.Format(CultureInfo.InvariantCulture,
                "active={0}|icons={1}|suppressed={2}|reason={3}|bounds={4}",
                lineActive ? 1 : 0,
                drawIcons,
                iconSuppressed ? 1 : 0,
                string.IsNullOrEmpty(reason) ? "unspecified" : reason,
                boundsKey);
        }

        internal static string FormatGhostOrbitLineDecision(
            uint vesselPid,
            string reason,
            bool lineActive,
            OrbitRendererBase.DrawIcons drawIcons,
            bool iconSuppressed,
            bool belowAtmosphere,
            bool hasBounds,
            double currentUT,
            double startUT,
            double endUT)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Orbit line decision: pid={0} reason={1} lineActive={2} drawIcons={3} iconSuppressed={4} belowAtmosphere={5} hasBounds={6} currentUT={7:F1} bounds=[{8:F1},{9:F1}] scene={10}",
                vesselPid,
                string.IsNullOrEmpty(reason) ? "unspecified" : reason,
                lineActive,
                drawIcons,
                iconSuppressed,
                belowAtmosphere,
                hasBounds,
                currentUT,
                hasBounds ? startUT : double.NaN,
                hasBounds ? endUT : double.NaN,
                HighLogic.LoadedScene);
        }

        /// <param name="windowCoverage">Pass a NON-Unknown value ONLY from a branch whose own
        /// condition IS a measurement of the drive clock against the recording's rendered body-frame
        /// window. <c>Outside</c> where the condition is <c>currentUT &gt; endUT</c> /
        /// <c>currentUT &lt; startUT</c>; <c>Inside</c> where the branch verified covering bounds. It
        /// rides the render intent to the end-of-frame probe, where the two together are the positive
        /// discriminator that keeps the gated <c>line-blink</c> anomaly from raising on a LEGITIMATE
        /// window transition (LINE-BLINK-JUMP-STRADDLE-DETECTOR-GAP).
        ///
        /// <para>Defaults <c>Unknown</c>, and every other branch MUST leave it there - the ones that
        /// merely log bounds beside a different reason; <c>stale-segment-awaiting-reseed</c>, whose
        /// "outside bounds" is the APPLIED SEGMENT bounds lagging INSIDE the window; and
        /// <c>terminal-visible</c>, which is LIT past the recorded window with no bounds at all and
        /// must therefore never read as covered. Widening this is how the exemption would start masking
        /// real blinks; <c>LineBlinkWindowExitExemptionTests</c> source-gates every stamp site by
        /// enum-value spelling and count.</para></param>
        /// <param name="handoff">Pass a NON-<c>None</c> value ONLY from a branch whose own condition IS
        /// the designed-handoff measurement. Today that is EXACTLY ONE branch: the
        /// <c>director-traced-path-suppress</c> return below, whose condition IS
        /// <c>ShadowRenderDriver.IsTracedPathOwnedThisFrame</c>. It rides the render intent to the
        /// end-of-frame probe, where <c>MapRenderTrace.ResolveTracedPathHandoffExempt</c> uses it (in
        /// conjunction with a proven inside-window lit half, and with the polyline's actual coverage
        /// whenever the ownership-publish surface ran) to keep the gated <c>line-blink</c> anomaly from
        /// raising on the DESIGNED StockConic -&gt; TracedPath descent handoff
        /// (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE).
        ///
        /// <para>Defaults <c>None</c>, and every other branch MUST leave it there - hiding the line for
        /// polyline ownership, below-atmosphere, a stale-segment reseed or a terminal suppress is a
        /// different fact, and stamping any of them would widen the exemption past its measurement.
        /// <c>LineBlinkWindowExitExemptionTests</c> source-gates the spelling and count.</para></param>
        private static void LogOrbitLineDecision(
            uint vesselPid,
            string reason,
            bool lineActive,
            OrbitRendererBase.DrawIcons drawIcons,
            bool iconSuppressed,
            bool belowAtmosphere,
            bool hasBounds,
            double currentUT,
            double startUT,
            double endUT,
            MapRenderTrace.RenderWindowCoverage windowCoverage =
                MapRenderTrace.RenderWindowCoverage.Unknown,
            MapRenderTrace.LineHandoffKind handoff =
                MapRenderTrace.LineHandoffKind.None)
        {
            // Record the authoritative line/icon decision so the end-of-frame MapRenderProbe can
            // reconcile it against the actually-rendered state on this same frame (decision-vs-truth,
            // second cut). Guarded by IsEnabled so disabled play never pays the drawIcons.ToString().
            if (MapRenderTrace.IsEnabled)
            {
                MapRenderTrace.RecordLineIntent(
                    vesselPid, lineActive, drawIcons.ToString(), reason, windowCoverage, handoff,
                    coveredFromUT: startUT);

                // Unified LineVisibilityChange EVENT: pair the decision/reason side (recordingId + WHY the
                // proto orbit line / icon appeared / disappeared / was suppressed) with the probe's pid-only
                // line.active / drawIcons truth, under one surface=ProtoOrbitLine grep. Change-detection
                // reuses the SAME BuildGhostOrbitLineDecisionStateKey signature as the GhostOrbitLine
                // VerboseOnChange below, so it emits exactly when the decision changes - no new per-frame
                // cost. This is the EVENT layer for the descent parking-conic-loiter-hold /
                // director-traced-path-suppress / past-body-frame-end reasons too.
                MapRenderTrace.EmitLineVisibilityOnChange(
                    vesselPid.ToString(CultureInfo.InvariantCulture),
                    GhostMapPresence.FindRecordingIdByVesselPid(vesselPid),
                    currentUT,
                    BuildGhostOrbitLineDecisionStateKey(
                        lineActive, drawIcons, iconSuppressed, reason, hasBounds, startUT, endUT),
                    FormatGhostOrbitLineDecision(
                        vesselPid, reason, lineActive, drawIcons, iconSuppressed,
                        belowAtmosphere, hasBounds, currentUT, startUT, endUT));
            }

            // M-A7 render-composition LINE-BRANCH capture (capture point 3): this is the SINGLE funnel
            // every one of the eleven Postfix branches passes through, so one call here records the
            // whole decision surface. Placed OUTSIDE the tracing gate above so the manifest works
            // tracing-off; the recorder change-debounces per pid and serializes the coverage stamp via
            // .ToString() on the parameter (it never spells the enum members - source gate).
            Parsek.MapRender.RenderCompositionRecorder.NoteLineBranch(
                vesselPid, reason, lineActive, (int)drawIcons, iconSuppressed,
                currentUT, startUT, endUT, windowCoverage);

            // Per ghost per render frame: the state key is rebuilt only when its inputs change and the
            // message only when the line is written, so a ghost whose decision holds formats nothing.
            if (ParsekLog.IsVerboseEnabled)
            {
                var decision = new OrbitLineDecisionLine(
                    vesselPid, reason, lineActive, drawIcons, iconSuppressed,
                    belowAtmosphere, hasBounds, currentUT, startUT, endUT);
                ParsekLog.VerboseOnChangeComposed(Tag,
                    OrbitLineDecisionLogKeys.Get(vesselPid),
                    OrbitLineDecisionLogKeys.Memo(vesselPid, decision.StateInputs, OrbitLineDecisionStateKeyBuilder),
                    decision,
                    OrbitLineDecisionFormatter);
            }
        }

        // Dropped with the ghost's other log keys in GhostMapPresence.ForgetGhostPidLogKeys.
        internal static readonly LogKeyCache<uint> OrbitLineDecisionLogKeys = new LogKeyCache<uint>(
            Tag, p => "pid-" + p.ToString(CultureInfo.InvariantCulture));

        /// <summary>The inputs of <see cref="BuildGhostOrbitLineDecisionStateKey"/>.</summary>
        internal readonly struct OrbitLineDecisionStateInputs : IEquatable<OrbitLineDecisionStateInputs>
        {
            internal readonly bool LineActive;
            internal readonly OrbitRendererBase.DrawIcons DrawIcons;
            internal readonly bool IconSuppressed;
            internal readonly string Reason;
            internal readonly bool HasBounds;
            internal readonly double StartUT;
            internal readonly double EndUT;

            internal OrbitLineDecisionStateInputs(
                bool lineActive, OrbitRendererBase.DrawIcons drawIcons, bool iconSuppressed,
                string reason, bool hasBounds, double startUT, double endUT)
            {
                LineActive = lineActive;
                DrawIcons = drawIcons;
                IconSuppressed = iconSuppressed;
                Reason = reason;
                HasBounds = hasBounds;
                StartUT = startUT;
                EndUT = endUT;
            }

            // Bitwise on the bounds, so a NaN matches itself and -0.0 never stands in for 0.0.
            public bool Equals(OrbitLineDecisionStateInputs other)
                => LineActive == other.LineActive
                    && DrawIcons == other.DrawIcons
                    && IconSuppressed == other.IconSuppressed
                    && string.Equals(Reason, other.Reason, StringComparison.Ordinal)
                    && HasBounds == other.HasBounds
                    && BitConverter.DoubleToInt64Bits(StartUT) == BitConverter.DoubleToInt64Bits(other.StartUT)
                    && BitConverter.DoubleToInt64Bits(EndUT) == BitConverter.DoubleToInt64Bits(other.EndUT);

            public override bool Equals(object obj)
                => obj is OrbitLineDecisionStateInputs other && Equals(other);

            public override int GetHashCode()
                => (Reason?.GetHashCode() ?? 0) ^ StartUT.GetHashCode() ^ (EndUT.GetHashCode() * 31);
        }

        /// <summary>The inputs of <see cref="FormatGhostOrbitLineDecision"/>.</summary>
        internal readonly struct OrbitLineDecisionLine
        {
            internal readonly uint VesselPid;
            internal readonly bool BelowAtmosphere;
            internal readonly double CurrentUT;
            internal readonly OrbitLineDecisionStateInputs StateInputs;

            internal OrbitLineDecisionLine(
                uint vesselPid, string reason, bool lineActive, OrbitRendererBase.DrawIcons drawIcons,
                bool iconSuppressed, bool belowAtmosphere, bool hasBounds, double currentUT,
                double startUT, double endUT)
            {
                VesselPid = vesselPid;
                BelowAtmosphere = belowAtmosphere;
                CurrentUT = currentUT;
                StateInputs = new OrbitLineDecisionStateInputs(
                    lineActive, drawIcons, iconSuppressed, reason, hasBounds, startUT, endUT);
            }
        }

        internal static readonly Func<OrbitLineDecisionStateInputs, string> OrbitLineDecisionStateKeyBuilder =
            k => BuildGhostOrbitLineDecisionStateKey(
                k.LineActive, k.DrawIcons, k.IconSuppressed, k.Reason, k.HasBounds, k.StartUT, k.EndUT);

        internal static readonly Func<OrbitLineDecisionLine, string> OrbitLineDecisionFormatter =
            l => FormatGhostOrbitLineDecision(
                l.VesselPid,
                l.StateInputs.Reason,
                l.StateInputs.LineActive,
                l.StateInputs.DrawIcons,
                l.StateInputs.IconSuppressed,
                l.BelowAtmosphere,
                l.StateInputs.HasBounds,
                l.CurrentUT,
                l.StateInputs.StartUT,
                l.StateInputs.EndUT);

        /// <summary>
        /// Asked before a branch shows the proto icon of a ghost the icon drive places: true when the
        /// icon may be shown, i.e. the drive's last placement was a visible one.
        ///
        /// <para>The drive (the OrbitDriver patch above) runs once per FixedUpdate (stock
        /// <c>VesselPrecalculate.MainPhysics</c>), this Postfix once per render frame. While the polyline
        /// owns the leg the drive defers to stock, which propagates the raw recorded epoch at the live
        /// clock: for a loop-shifted ghost that is nowhere near its orbit. A render frame with no
        /// FixedUpdate (above the physics rate, or for as long as the game is paused) must therefore not
        /// show the icon where stock left it.
        /// Membership in <see cref="GhostMapPresence.ghostsWithSuppressedIcon"/> IS that fact: the drive
        /// adds the pid whenever it clamps the icon or defers a Director-tracked ghost to stock, and for
        /// a ghost with bounds only a visible drive placement removes it, so a pid still in the set here
        /// has not been placed since it was hidden. Place it now, on this frame.</para>
        ///
        /// <para>False when the drive refused (a degenerate orbit, a missing driver): the pid
        /// is still in the set, so the caller keeps the proto icon off and the non-proto marker decision
        /// (<see cref="GhostMapPresence.ResolveMarkerDrawDecision"/>, which reads the same set) draws
        /// instead. One set membership test when nothing is hidden.</para>
        /// </summary>
        internal static bool EnsurePlacedForReveal(
            OrbitRendererBase renderer, uint pid, string branch, double currentUT)
        {
            return !GhostMapPresence.IsIconSuppressed(pid)
                || DriveHiddenIconOnRenderFrame(renderer, pid, branch, currentUT);
        }

        /// <summary>
        /// The placement pass's reveal for a Conic frame whose branch shows the icon wherever the
        /// drive put it (<see cref="LineBranchDecision.RevealPending"/>): one drive at the live
        /// clock, so the icon leaves the last Placed pose on the frame the conic shows again.
        /// </summary>
        internal static void DriveRevealForPass(
            OrbitRendererBase renderer, uint pid, string branch, double currentUT)
        {
            DriveHiddenIconOnRenderFrame(renderer, pid, branch, currentUT);
        }

        // NoInlining: the Unity reads stay out of the headless-tested caller.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool DriveHiddenIconOnRenderFrame(
            OrbitRendererBase renderer, uint pid, string branch, double currentUT)
        {
            OrbitDriver driver = renderer != null ? renderer.driver : null;
            System.Action drive = null;
            if (driver != null && driver.orbit != null)
                drive = driver.updateFromParameters;
            return DriveHiddenIconForReveal(pid, branch, drive, Time.frameCount, currentUT);
        }

        /// <summary>
        /// The Unity-free core of <see cref="EnsurePlacedForReveal"/> for a pid that IS hidden: runs
        /// <paramref name="drive"/> (the patched <c>updateFromParameters</c>; null when the driver cannot
        /// run) and reports whether it placed the icon visibly, read off the set the drive itself writes.
        /// </summary>
        internal static bool DriveHiddenIconForReveal(
            uint pid, string branch, System.Action drive, int frame, double currentUT)
        {
            drive?.Invoke();
            bool placed = !GhostMapPresence.IsIconSuppressed(pid);
            ParsekLog.VerboseRateLimited("GhostOrbitIcon",
                (placed ? "reveal-drive-" : "reveal-refused-")
                    + pid.ToString(CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture,
                    "Icon reveal {0} pid={1} frame={2} branch={3} liveUT={4:F1} hasDriver={5}",
                    placed
                        ? "drove the icon (no physics step placed it since it was hidden)"
                        : "refused (the drive did not place the icon visibly)",
                    pid, frame, branch, currentUT, drive != null),
                1.0);
            return placed;
        }

        /// <summary>
        /// One line-classifier decision: which branch the ghost's proto line is on this frame, what
        /// the branch would draw (the conic line, and the icon on it), and the trace stamps the
        /// branch's own condition measures. The placement pass (execution order -45) asks it once per
        /// ghost per frame and turns it into the frame's <see cref="GhostIconPlacement"/>; the Postfix
        /// reads the same decision back, so the branch is classified once and its side effects (the
        /// polyline stamp, the reveal drive, the suppressed-set writes) run once.
        /// </summary>
        internal struct LineBranchDecision
        {
            public int Frame;
            public string Reason;

            /// <summary>The branch draws the conic line.</summary>
            public bool LineActive;

            /// <summary>The icon the branch shows on the conic (NONE when it shows none).</summary>
            public OrbitRendererBase.DrawIcons Icons;

            /// <summary>The terminal-visible branch: no recorded bounds, the orbit came from a seed.</summary>
            public bool Terminal;

            /// <summary>A branch that shows the icon wherever the drive put it found the icon hidden
            /// (held off its conic): on a Conic frame the placement pass drives it onto the conic
            /// before stock draws it (<see cref="DriveRevealForPass"/>).</summary>
            public bool RevealPending;

            public bool BelowAtmosphere;
            public bool HasBounds;
            public double StartUT;
            public double EndUT;
            public MapRenderTrace.RenderWindowCoverage Coverage;
            public MapRenderTrace.LineHandoffKind Handoff;
        }

        // The pass's classification of this frame, per pid, read back by the Postfix.
        private static readonly Dictionary<uint, LineBranchDecision> passDecisions =
            new Dictionary<uint, LineBranchDecision>();

        internal static void ResetPassDecisionsForTesting()
        {
            passDecisions.Clear();
        }

        /// <summary>Drops every stored pass decision (a scene change).</summary>
        internal static void ClearPassDecisions()
        {
            passDecisions.Clear();
        }

        /// <summary>
        /// The placement pass's entry: classifies the ghost's line branch on <paramref name="frame"/>
        /// and keeps the decision for the Postfix of the same frame.
        /// </summary>
        internal static LineBranchDecision ClassifyForPass(
            OrbitRendererBase renderer, uint pid, double currentUT, int frame)
        {
            LineBranchDecision d = ClassifyLineBranch(renderer, pid, currentUT, frame);
            passDecisions[pid] = d;
            return d;
        }

        /// <summary>
        /// PURE: what the stock renderer draws for a ghost this frame. With a placement this frame
        /// the line is on exactly on a Conic frame (the line is hidden with the line flag, never with
        /// its opacity) and the icon is the branch's conic icon on a Conic frame, OBJ on a Placed
        /// frame and none otherwise. Without one, the branch decides as before.
        /// A Placed carrier orbit (map icons step 8) is never the ghost's path: with no placement
        /// this frame (the pass did not see it) its line and icon stay off.
        /// A Conic frame whose line rule holds a short piece
        /// (<see cref="GhostStockLineRule.HeldShortPiece"/>) keeps the icon and draws no line.
        /// </summary>
        internal static void ResolveRendererState(
            bool hasPlacement,
            bool carrierOrbit,
            GhostIconMode mode,
            bool branchLineActive,
            OrbitRendererBase.DrawIcons branchIcons,
            out bool lineActive,
            out OrbitRendererBase.DrawIcons icons,
            GhostStockLineRule lineRule = GhostStockLineRule.NotAsked)
        {
            if (!hasPlacement && carrierOrbit)
            {
                lineActive = false;
                icons = OrbitRendererBase.DrawIcons.NONE;
                return;
            }
            if (!hasPlacement)
            {
                lineActive = branchLineActive;
                icons = branchIcons;
                return;
            }
            lineActive = GhostIconPlacement.IsStockLineShownByPlacement(true, mode, lineRule);
            switch (mode)
            {
                case GhostIconMode.Conic: icons = branchIcons; break;
                case GhostIconMode.Placed: icons = OrbitRendererBase.DrawIcons.OBJ; break;
                default: icons = OrbitRendererBase.DrawIcons.NONE; break;
            }
        }

        // Runs inside stock's per-renderer LateUpdate, every frame: timed as the FrameProbe's orbit
        // line section (one bool read while no probe window is open).
        internal static void Postfix(OrbitRendererBase __instance)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                PostfixCore(__instance);
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.OrbitLine, frameCostT0);
            }
        }

        private static void PostfixCore(OrbitRendererBase __instance)
        {
            if (__instance.vessel == null)
                return;

            uint pid = __instance.vessel.persistentId;
            if (!GhostMapPresence.IsGhostMapVessel(pid))
                return;

            var line = __instance.OrbitLine;
            if (line == null)
            {
                ParsekLog.VerboseRateLimited(Tag,
                    "missing-line-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Orbit line decision skipped: pid={0} reason=missing-orbit-line scene={1}",
                        pid,
                        HighLogic.LoadedScene),
                    5.0);
                return;
            }

            int frame = Time.frameCount;
            double currentUT = Planetarium.GetUniversalTime();
            // The pass classified this ghost on this frame: read its decision back rather than
            // classify again, so the reveal drive and the suppressed-set writes run once. A ghost the
            // pass did not see (no placement this frame) classifies here, as before.
            LineBranchDecision d;
            if (!passDecisions.TryGetValue(pid, out d) || d.Frame != frame)
                d = ClassifyLineBranch(__instance, pid, currentUT, frame);

            bool hasPlacement = GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement placement);
            ResolveRendererState(hasPlacement, GhostMapPresence.IsPlacedCarrierGhostPid(pid),
                placement.Mode, d.LineActive, d.Icons,
                out bool lineActive, out OrbitRendererBase.DrawIcons icons, placement.LineRule);
            // Another mod flies the map camera and has every orbit line off: this runs after its
            // own switch-off of the frame and would put the replay's line back. Stock drew nothing
            // then, so there is no clip for HoldLineAtDraw to look for.
            bool held = MapPictureHold.LinesHidden;
            if (held)
            {
                lineActive = false;
                icons = OrbitRendererBase.DrawIcons.NONE;
            }
            // Stock drew no line and switched it off when its map filter hides the ship; this runs after it.
            bool filtered = lineActive && !MapViewFiltering.CheckAgainstFilter(__instance.vessel);
            if (filtered)
                lineActive = false;
            if (lineActive)
                lineActive = !HoldLineAtDraw(__instance, pid, frame, d.Reason, hasPlacement);
            line.active = lineActive;
            __instance.drawIcons = icons;
            LogOrbitLineDecision(
                pid,
                held ? MapPictureHold.Reason : filtered ? GhostMapFilter.Reason : d.Reason,
                line.active,
                __instance.drawIcons,
                GhostMapPresence.IsIconSuppressed(pid),
                d.BelowAtmosphere,
                d.HasBounds,
                currentUT,
                d.StartUT,
                d.EndUT,
                d.Coverage,
                d.Handoff);
        }

        /// <summary>
        /// The stock line rule at the point of truth (map icons plan step 7): a shown line whose
        /// conic dips under the ground is held off unless the arc Prefix clipped it this frame
        /// (<see cref="GhostIconPlacement.ShouldHoldLineAtDraw"/>). The placement pass predicts the
        /// same answer before stock draws, so this fires only when the prediction and stock
        /// disagree (or for a ghost the pass did not see): a Warn when the line would have shown,
        /// so a test flight reads it as a defect.
        /// </summary>
        private static bool HoldLineAtDraw(
            OrbitRendererBase renderer, uint pid, int frame, string branch, bool hasPlacement)
        {
            Orbit orbit = renderer.driver?.orbit;
            CelestialBody body = orbit?.referenceBody;
            bool above = orbit != null && body != null
                && GhostIconPlacement.IsLowPointAboveSurface(orbit.semiMajorAxis, orbit.eccentricity, body.Radius);
            if (!GhostIconPlacement.ShouldHoldLineAtDraw(
                    true, above, GhostOrbitArcPatch.WasClippedOnFrame(pid, frame)))
                return false;
            if (!StockLineOpacity.TryRead(renderer, out float opacity) || opacity > 0f)
            {
                ParsekLog.WarnRateLimited(Tag, "line-held-at-draw-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Stock line held at draw: pid={0} branch={1} placement={2} drawMode={3} "
                        + "periapsisAlt={4:F0} reason=underground-no-clip",
                        pid, branch ?? "-", hasPlacement, renderer.drawMode,
                        orbit != null && body != null
                            ? orbit.semiMajorAxis * (1.0 - orbit.eccentricity) - body.Radius
                            : double.NaN),
                    30.0);
            }
            return true;
        }

        /// <summary>
        /// The line branch of a ghost map vessel this frame, top-down: the Director's TracedPath
        /// leg, the polyline owning the phase, below the atmosphere, the Director's StockConic, the
        /// body-frame window (<see cref="ClassifyBodyFrame"/>) and the terminal population
        /// (<see cref="ClassifyTerminal"/>). Runs each branch's side effects (the polyline stamp, the
        /// reveal drive, the suppressed-set writes) but writes nothing to the renderer: the placement
        /// pass and the Postfix do, from the frame's placement.
        /// </summary>
        internal static LineBranchDecision ClassifyLineBranch(
            OrbitRendererBase renderer, uint pid, double currentUT, int frame)
        {
            var d = new LineBranchDecision
            {
                Frame = frame,
                Icons = OrbitRendererBase.DrawIcons.NONE,
                StartUT = double.NaN,
                EndUT = double.NaN,
                Coverage = MapRenderTrace.RenderWindowCoverage.Unknown,
                Handoff = MapRenderTrace.LineHandoffKind.None,
            };

            // Director TracedPath suppression, checked FIRST so it pre-empts the polyline-owns / show
            // branches deterministically: the spine's active segment for this ghost is a non-orbital
            // leg, so the polyline owns it.
            if (Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, frame))
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = "director-traced-path-suppress";
                // THE handoff stamp, and the only one: this branch's own condition
                // (IsTracedPathOwnedThisFrame) IS the measurement. It deliberately does NOT stamp the
                // window coverage: this decision hides the line because the spine handed the leg to
                // the polyline, not because the clock left the recording's body-frame window. See
                // MapRenderTrace.ResolveTracedPathHandoffExempt
                // (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE).
                d.Handoff = MapRenderTrace.LineHandoffKind.TracedPathOwned;
                return d;
            }

            // Polyline ownership (PR #970): while the map-view trajectory polyline draws this
            // recording's CURRENT non-orbital leg, the proto line and icon are off (the placement pass
            // places the stock icon at the published polyline head instead). The "polyline owning"
            // real-time stamp is KEPT: the post-release grace below and the labeled marker read it.
            if (GhostMapPresence.IsPolylineOwningGhostPhase(pid))
            {
                GhostMapPresence.StampPolylineOwning(pid);
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = "polyline-owns-phase";
                return d;
            }

            // Below-atmosphere floor: a Keplerian orbit is meaningless under drag.
            CelestialBody body = renderer.driver?.referenceBody;
            bool belowAtmosphere = GhostMapPresence.IsOrbitLineBelowAtmosphere(body, renderer.vessel.orbit);
            bool hasBodyFrameBounds = GhostMapPresence.TryGetBodyFrameOrbitBoundsForGhostVessel(
                pid, currentUT, out double startUT, out double endUT);
            d.BelowAtmosphere = belowAtmosphere;
            if (belowAtmosphere)
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = hasBodyFrameBounds ? "below-atmosphere" : "terminal-below-atmosphere";
                d.HasBounds = hasBodyFrameBounds;
                if (hasBodyFrameBounds)
                {
                    d.StartUT = startUT;
                    d.EndUT = endUT;
                }
                return d;
            }

            // THE SPINE DECIDES: a Director-driven StockConic ghost shows its line here, gated on the
            // applied segment bounds covering the live clock.
            bool haveAppliedBounds = GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                pid, currentUT, out double segStartUT, out double segEndUT);
            bool appliedBoundsCoverHead =
                haveAppliedBounds && currentUT >= segStartUT && currentUT <= segEndUT;
            if (appliedBoundsCoverHead
                && Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, frame))
            {
                // The icon shows only where the drive put it: the reveal drives it here when no
                // physics step did, and the drive itself takes the pid out of the suppressed set.
                bool iconPlaced = EnsurePlacedForReveal(
                    renderer, pid, "director-stockconic-visible", currentUT);
                d.LineActive = true;
                d.Icons = iconPlaced
                    ? OrbitRendererBase.DrawIcons.OBJ
                    : OrbitRendererBase.DrawIcons.NONE;
                d.Reason = "director-stockconic-visible";
                d.HasBounds = true;
                d.StartUT = segStartUT;
                d.EndUT = segEndUT;
                // LIT and provably INSIDE covered bounds (the branch is gated on
                // appliedBoundsCoverHead): the lit half's positive fact, see
                // MapRenderTrace.ClassifyLineToggle.
                d.Coverage = MapRenderTrace.RenderWindowCoverage.Inside;
                return d;
            }

            // RETAINED legacy fallback: every branch below serves ONLY ghosts the Director does not
            // drive this frame (a declined re-aim window, terminal-orbit / endpoint-tail protos, the
            // seg-drive reseed lag and the no-bounds transients).
            if (hasBodyFrameBounds)
                return ClassifyBodyFrame(renderer, pid, currentUT, d, startUT, endUT,
                    haveAppliedBounds, appliedBoundsCoverHead, segStartUT, segEndUT);
            return ClassifyTerminal(pid, frame, d);
        }

        /// <summary>
        /// The body-frame branches: the clock outside the window (the parking-conic loiter hold, or
        /// the window-exit off), the stale applied segment, and the visible body frame.
        /// </summary>
        private static LineBranchDecision ClassifyBodyFrame(
            OrbitRendererBase renderer, uint pid, double currentUT, LineBranchDecision d,
            double startUT, double endUT,
            bool haveAppliedBounds, bool appliedBoundsCoverHead, double segStartUT, double segEndUT)
        {
            d.HasBounds = true;
            d.StartUT = startUT;
            d.EndUT = endUT;
            bool pastEnd = currentUT > endUT;
            bool beforeStart = currentUT < startUT;
            if (pastEnd || beforeStart)
            {
                // Re-aim descent parking-conic LINE HOLD: a descent-trigger transfer member in the
                // captureShift loiter gap keeps its parking ellipse drawn until the live descent
                // trigger fires. Past-end only.
                bool holdActive =
                    GhostMapPresence.TryGetParkingConicLineHold(pid, currentUT, out _);
                bool hold = ShouldHoldParkingConicLine(
                    pastEnd, belowAtmosphere: false, beforeStart, holdActive,
                    IsOrbitFiniteElliptical(renderer.vessel?.orbit));
                if (hold)
                {
                    // Place a hidden icon before showing it. The result is not read: the hold shows
                    // the icon whatever the drive decides.
                    EnsurePlacedForReveal(renderer, pid, "parking-conic-loiter-hold", currentUT);
                    GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
                    d.LineActive = true;
                    d.Icons = OrbitRendererBase.DrawIcons.OBJ;
                    d.Reason = "parking-conic-loiter-hold";
                    // LIT, and OUTSIDE the window: the one decision that holds the line lit out
                    // there, so a toggle pair that pivots on it has nothing inside the window and is
                    // a real on-screen flash (ResolveWindowTransitionExempt declines it).
                    d.Coverage = MapRenderTrace.RenderWindowCoverage.Outside;
                    return d;
                }
                d.Reason = pastEnd ? "past-body-frame-end" : "before-body-frame-start";
                // THE window-exit OFF: the enclosing condition IS the measurement, so the darkness
                // is "there is no recorded arc at this clock". The dark half the line-blink
                // exemption is built on, see MapRenderTrace.ClassifyLineToggle.
                d.Coverage = MapRenderTrace.RenderWindowCoverage.Outside;
                return d;
            }

            // Stale-segment guard: the reseed lags the head right after a propulsive -> orbital
            // handoff, so keep the line off until the APPLIED segment bounds cover the head.
            if (haveAppliedBounds && !appliedBoundsCoverHead)
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = "stale-segment-awaiting-reseed";
                d.StartUT = segStartUT;
                d.EndUT = segEndUT;
                return d;
            }

            // Inside a body frame, above atmosphere: line + vessel icon. The icon shows only where
            // the drive put it; without applied bounds the drive never takes the pid out of the
            // suppressed set, so that population keeps the drive's live-clock placement.
            bool iconPlaced = true;
            if (haveAppliedBounds)
                iconPlaced = EnsurePlacedForReveal(renderer, pid, "visible-body-frame", currentUT);
            else
            {
                // This population shows the icon wherever the drive put it; one the placement pass
                // held off its conic is driven there by the pass once the frame is Conic.
                d.RevealPending = GhostMapPresence.IsIconSuppressed(pid);
                GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            }
            d.LineActive = true;
            d.Icons = iconPlaced
                ? OrbitRendererBase.DrawIcons.OBJ
                : OrbitRendererBase.DrawIcons.NONE;
            d.Reason = "visible-body-frame";
            // LIT and provably INSIDE the body-frame window: control reaches here only after the
            // pastEnd || beforeStart block returned.
            d.Coverage = MapRenderTrace.RenderWindowCoverage.Inside;
            return d;
        }

        /// <summary>
        /// The no-bounds branches: the post-polyline-release grace, the Director's no-bounds
        /// transient, and the terminal-orbit population (a proto parked on its recording's terminal
        /// ellipse). The terminal branch is a conic candidate only: the placement pass shows it as
        /// Conic only when no recorded pose is at the head (<see cref="GhostIconPlacement.ResolveMode"/>).
        /// </summary>
        private static LineBranchDecision ClassifyTerminal(uint pid, int frame, LineBranchDecision d)
        {
            // Post-polyline-release grace: the next orbital segment is not applied yet, so the
            // renderer still holds the previous segment's ellipse.
            bool postPolylineReleaseGrace =
                GhostMapPresence.IsPolylineRecentlyOwningGhostPhase(pid, PolylineReleaseGraceSeconds)
                && !GhostMapPresence.IsPolylineOwningGhostPhase(pid);
            if (postPolylineReleaseGrace)
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = "post-polyline-release-grace";
                return d;
            }

            // Director no-bounds suppression: the legacy gap-glide cleared the segment bounds and
            // reseeded a phantom eccentric orbit; showing it is the residual icon teleport.
            if (Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(pid, frame))
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                d.Reason = "director-terminal-suppress";
                return d;
            }

            // Terminal-orbit population (not spine-modeled): the vessel icon alone, as stock draws an
            // unselected vessel (GhostMapPresence.GhostConicDrawIcons; no Ap / Pe / AN / DN). A hidden
            // icon (the placement pass held it off its conic last frame) is driven onto the conic by
            // the pass once the frame is Conic; a Placed frame never pays for that drive.
            d.RevealPending = GhostMapPresence.IsIconSuppressed(pid);
            GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            d.LineActive = true;
            d.Icons = GhostMapPresence.GhostConicDrawIcons;
            d.Terminal = true;
            d.Reason = "terminal-visible";
            return d;
        }
    }

    /// <summary>
    /// Stock's protected <c>OrbitRendererBase.lineOpacity</c> (KSP 1.12.5: <c>family float32</c>),
    /// the zoom fade <c>DrawOrbit</c> returns on at 0 before it recomputes the spline. Resolved on
    /// first use (never in a headless test that does not read it); a missing field reads unknown. The
    /// pure half is stock's step of that fade, verbatim.
    /// </summary>
    internal static class StockLineOpacity
    {
        /// <summary>
        /// PURE: stock's <c>SplineOpacityUpdate</c> opacity step, verbatim (decompiled KSP 1.12.5):
        /// strictly inside (lower, upper) with the opacity under 1, it rises by 0.25 per second,
        /// capped at 1; otherwise a positive opacity falls by 0.25 per second, floored at 0.
        /// </summary>
        internal static float NextStep(
            float opacity, float ratio, float lower, float upper, float deltaTime)
        {
            if (ratio > lower && ratio < upper && opacity < 1f)
                return Math.Min(1f, opacity + 0.25f * deltaTime);
            if (opacity > 0f)
                return Math.Max(0f, opacity - 0.25f * deltaTime);
            return opacity;
        }

        /// <summary>
        /// PURE: stock's <c>getCamVsSmaRatio</c> for a length: the map camera distance over the
        /// length in scaled space, 0 for a NaN.
        /// </summary>
        internal static float CamVsLengthRatio(
            double cameraDistance, double length, double inverseScaleFactor)
        {
            double ratio = cameraDistance / (Math.Abs(length) * inverseScaleFactor);
            return double.IsNaN(ratio) ? 0f : (float)ratio;
        }

        /// <summary>
        /// PURE: the opacity stock's <c>SplineOpacityUpdate</c> leaves for the line it is about to
        /// draw on an orbit of <paramref name="length"/> (decompiled KSP 1.12.5): 1 when focused,
        /// else one step from <paramref name="opacity"/>, with ratio 0 for an orbit it does not
        /// render from here.
        /// </summary>
        internal static float PredictOpacityAtDraw(
            float opacity, bool isFocused, bool renderable, double cameraDistance, double length,
            double inverseScaleFactor, float lower, float upper, float deltaTime)
        {
            if (isFocused)
                return 1f;
            float ratio = renderable
                ? CamVsLengthRatio(cameraDistance, length, inverseScaleFactor)
                : 0f;
            return NextStep(opacity, ratio, lower, upper, deltaTime);
        }

        private static class Holder
        {
            internal static readonly AccessTools.FieldRef<OrbitRendererBase, float> Ref = Resolve();

            private static AccessTools.FieldRef<OrbitRendererBase, float> Resolve()
            {
                try
                {
                    System.Reflection.FieldInfo f = AccessTools.Field(typeof(OrbitRendererBase), "lineOpacity");
                    if (f == null || f.FieldType != typeof(float))
                        return null;
                    return AccessTools.FieldRefAccess<OrbitRendererBase, float>("lineOpacity");
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        /// <summary>In-game test seam: sets the renderer's line opacity (a freshly built ghost
        /// renderer has not faded in yet); false when the field cannot be read.</summary>
        internal static bool TrySetForTesting(OrbitRendererBase renderer, float opacity)
        {
            if (renderer == null || Holder.Ref == null)
                return false;
            try
            {
                Holder.Ref(renderer) = opacity;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The opacity the line will have when stock draws it this frame on <paramref name="orbit"/>:
        /// the value now carried through stock's own step
        /// (<see cref="PredictOpacityAtDraw"/>). The value now belongs to the
        /// last frame's orbit: a ghost that leaves a moon carries that orbit's 0 onto the planet's.
        /// The value now when the map camera cannot be read; false when the opacity cannot.
        /// </summary>
        internal static bool TryPredictAtDraw(OrbitRendererBase renderer, Orbit orbit, out float opacity)
        {
            if (!TryRead(renderer, out opacity))
                return false;
            MapObject target = PlanetariumCamera.fetch != null ? PlanetariumCamera.fetch.target : null;
            if (orbit == null || orbit.referenceBody == null || target == null || MapView.MapCamera == null)
                return true;
            CelestialBody looksAt = target.celestialBody != null
                ? target.celestialBody
                : target.orbit?.referenceBody;
            bool landed = renderer.vessel != null && renderer.vessel.LandedOrSplashed;
            opacity = PredictOpacityAtDraw(opacity, renderer.isFocused,
                looksAt != null && renderer.IsRenderableOrbit(orbit, looksAt),
                MapView.MapCamera.Distance, landed ? orbit.referenceBody.Radius : orbit.semiMajorAxis,
                ScaledSpace.InverseScaleFactor,
                renderer.lowerCamVsSmaRatio, renderer.upperCamVsSmaRatio, Time.deltaTime);
            return true;
        }

        /// <summary>The renderer's line opacity; false when it cannot be read.</summary>
        internal static bool TryRead(OrbitRendererBase renderer, out float opacity)
        {
            opacity = 1f;
            if (renderer == null || Holder.Ref == null)
                return false;
            try
            {
                opacity = Holder.Ref(renderer);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Pure: is the vessel currently on the visible orbital arc between startUT and endUT?
    /// Uses orbital time (getObtAtUT) which is monotonically increasing within a period,
    /// avoiding the sign mismatch bugs in eccentric/true anomaly (#212b).
    /// </summary>
    internal static class GhostOrbitArcCheck
    {
        internal static bool IsOnOrbitalArc(Orbit orbit, double startUT, double endUT, double currentUT)
        {
            double period = orbit.period;
            if (period <= 0) return true; // degenerate orbit — show by default

            // Normalize all orbital times to [0, period)
            double obtStart = ((orbit.getObtAtUT(startUT) % period) + period) % period;
            double obtEnd = ((orbit.getObtAtUT(endUT) % period) + period) % period;
            double obtNow = ((orbit.getObtAtUT(currentUT) % period) + period) % period;

            // If the arc spans the full period (or more), the vessel is always on arc
            if (endUT - startUT >= period) return true;

            // Standard range check with wraparound handling
            if (obtStart <= obtEnd)
                return obtNow >= obtStart && obtNow <= obtEnd;
            else
                return obtNow >= obtStart || obtNow <= obtEnd;
        }
    }

    /// <summary>
    /// Pure anomaly/radius math for the orbit-line arc clip, split out so the elliptical-vs-
    /// hyperbolic branching can be unit-tested off the Unity runtime (the surrounding clip is
    /// KSP-Orbit-coupled). All inputs are plain doubles; no Orbit reference.
    /// </summary>
    internal static class ArcAnomalyMath
    {
        /// <summary>
        /// Elliptical periapsis-wraparound test: when the arc's start true anomaly exceeds its end
        /// true anomaly, the arc crosses periapsis (V=0) and the eccentric-anomaly range must be
        /// rebased negative to stay monotonic. Hyperbolas are monotonic in anomaly and never wrap,
        /// so callers must gate this to the elliptical case (this predicate does not self-gate).
        /// </summary>
        internal static bool NeedsPeriapsisWraparound(double fromTrueAnomaly, double toTrueAnomaly)
            => fromTrueAnomaly > toTrueAnomaly;

        /// <summary>
        /// Rebase the start eccentric anomaly across periapsis: E -> -(2pi - E). Elliptical only.
        /// </summary>
        internal static double ApplyPeriapsisWraparound(double fromEccAnomaly)
            => -(Math.PI * 2.0 - fromEccAnomaly);

        /// <summary>
        /// Conic radius at an anomaly endpoint, for the log-only altitude diagnostic. Elliptical
        /// form r = sma*(1 - ecc*cos(E)); hyperbolic form r = sma*(1 - ecc*cosh(H)) (sma&lt;0 for a
        /// hyperbola keeps r positive). Dispatched on the hyperbolic flag rather than re-deriving
        /// it so the caller's single ecc&gt;1 decision stays authoritative.
        /// </summary>
        internal static double EndpointRadius(double semiMajorAxis, double eccentricity, double anomaly, bool hyperbolic)
            => hyperbolic
                ? semiMajorAxis * (1.0 - eccentricity * Math.Cosh(anomaly))
                : semiMajorAxis * (1.0 - eccentricity * Math.Cos(anomaly));
    }

    /// <summary>
    /// Clips the ghost orbit line to only show the arc between the orbit segment's
    /// startUT and endUT, instead of the full Keplerian ellipse. Without this patch,
    /// suborbital ghosts show orbit lines passing through the planet surface.
    ///
    /// Uses the same eccentric anomaly arc-clipping logic as KSP's own
    /// PatchRendering / Trajectory.UpdateFromOrbit() — proven, battle-tested.
    ///
    /// Only applies to segment-based ghosts (those with entries in ghostOrbitBounds).
    /// Terminal-orbit ghosts (stable orbits) render the stock full ellipse.
    /// Full-period segments fall through to stock rendering. Hyperbolic (ecc>1)
    /// escape/flyby segments are clipped too, via the same eccentric-anomaly open-arc path
    /// (the stock Orbit anomaly/position helpers are hyperbolic-safe); only exactly-parabolic
    /// (ecc==1) orbits fall through to stock.
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "UpdateSpline")]
    internal static class GhostOrbitArcPatch
    {
        private const string Tag = "GhostOrbitArc";

        // Map-geometry dump tap (automation-only; the DumpMapGeometry seam verb arms it for one
        // capture and disarms it after). While armed, each clip this Prefix applies records the
        // LIVE-frame window it clipped to and the frame, so the dump's orbit-line `ut` is the
        // window of the arc actually drawn, not a re-derivation. Unarmed it costs one bool read.
        private static bool drawnArcTapArmed;
        private static readonly Dictionary<uint, DrawnArcClip> drawnArcClips =
            new Dictionary<uint, DrawnArcClip>();

        private struct DrawnArcClip
        {
            internal int Frame;
            internal double StartUT;
            internal double EndUT;
        }

        /// <summary>Arms or disarms the arc-clip tap; disarming forgets every note.</summary>
        internal static void SetDrawnArcTapArmed(bool armed)
        {
            drawnArcTapArmed = armed;
            if (!armed)
                drawnArcClips.Clear();
        }

        /// <summary>The live-frame window this Prefix clipped <paramref name="pid"/>'s line to
        /// in <paramref name="frame"/>; false when it did not clip that frame (stock drew the
        /// line: no bounds, a full period or more, parabolic, degenerate) or the tap is off.</summary>
        internal static bool TryGetDrawnArcClip(uint pid, int frame, out double startUT, out double endUT)
        {
            startUT = 0;
            endUT = 0;
            if (!drawnArcClips.TryGetValue(pid, out DrawnArcClip c) || c.Frame != frame)
                return false;
            startUT = c.StartUT;
            endUT = c.EndUT;
            return true;
        }

        /// <summary>What the arc clip decides for one ghost's line on one frame, before stock samples
        /// anything (<see cref="PlanArcClip"/>).</summary>
        internal enum ArcClipOutcome
        {
            /// <summary>The ghost has no visible orbit bounds: stock draws the whole conic.</summary>
            NoBounds = 0,
            /// <summary>The renderer has no orbit.</summary>
            NoOrbit = 1,
            /// <summary>An exactly-parabolic orbit: stock draws it.</summary>
            Parabolic = 2,
            /// <summary>The arc plan draws stock's full ellipse (a stay, a period or more).</summary>
            Stock = 3,
            /// <summary>The arc plan samples the window <c>[FromRaw, ToRaw]</c>.</summary>
            Sample = 4,
        }

        /// <summary>The arc clip's plan for one ghost on one frame.</summary>
        internal struct ArcClipPlan
        {
            public ArcClipOutcome Outcome;
            public string RecordingId;
            public MapLineGroups.RunArcAnswer Answer;
            public MapLineGroups.ArcDrawPlan Plan;
            public bool Hyperbolic;
            /// <summary>The sampled window in the orbit's own clock (the drive's effUT off the
            /// Director drive).</summary>
            public double FromRaw;
            public double ToRaw;
        }

        /// <summary>
        /// The arc clip's decision for <paramref name="pid"/>'s line this frame, read from the same
        /// inputs the Prefix reads and nothing else: the visible bounds, the orbit, the forward run's
        /// stored answer and the vessel's fallback facts (design-map-lines-by-section.md 3.3), and the
        /// drive's clock. The Prefix draws from it; the placement pass asks it before stock draws to
        /// know whether the clip will run (<see cref="PredictClipThisFrame"/>). Logs nothing.
        /// </summary>
        internal static ArcClipPlan PlanArcClip(uint pid, Orbit orbit, double currentUT, int frame)
        {
            var p = new ArcClipPlan { Outcome = ArcClipOutcome.NoBounds };
            if (!GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                pid, currentUT, out double startUT, out double endUT))
                return p;
            if (orbit == null)
            {
                p.Outcome = ArcClipOutcome.NoOrbit;
                return p;
            }

            // Hyperbolic (ecc>=1) escape/flyby segments take the open-arc clip below: the same
            // eccentric-anomaly bounds + stock sampler as the ellipse, minus the three
            // periodicity-only steps (full-period early-return, periapsis wraparound, elliptical
            // radius diagnostic). Verified hyperbolic-safe against the stock Orbit API
            // (EccentricAnomalyAtUT -> solveEccentricAnomalyHyp, GetTrueAnomaly sinh/cosh branch,
            // getPositionFromEccAnomalyWithSemiMinorAxis ecc>1 branch). ecc==1 (parabolic) is a
            // degenerate edge the stock sampler returns the origin for; route it to stock instead.
            p.Hyperbolic = orbit.eccentricity > 1.0;
            if (orbit.eccentricity >= 1.0 && !p.Hyperbolic)
            {
                p.Outcome = ArcClipOutcome.Parabolic;
                return p;
            }

            // Map lines by section (design-map-lines-by-section.md 3.3, step 6): the forward run's
            // stored answer shapes the line, as one pure decision (MapLineGroups.DecideGhostArcDraw).
            // A stay the forward pass counted as drawn whole is stock's full ellipse while the live
            // orbit is the conic its stay test read (a map vessel can carry its creation seed or the
            // previous conic until the map lifecycle replaces it; that frame is clipped instead);
            // a line stored over a period or more is stock's full ellipse (today's rule); any other line samples
            // the plan's window, from the head to the group's stop for a grouped conic, today's
            // segment span on a fallback or with no answer this frame. Everything below reads the
            // plan, never the bounds again, so the sampled window, the log and the tap agree.
            p.RecordingId = GhostMapPresence.FindRecordingIdByVesselPid(pid);
            p.Answer = Parsek.Display.GhostTrajectoryPolylineRenderer.Driver.GetRunArcAnswer(p.RecordingId, frame);
            p.Plan = MapLineGroups.DecideGhostArcDraw(pid,
                Parsek.Display.GhostTrajectoryPolylineRenderer.ReadArcPidFacts(pid), p.Answer, currentUT,
                startUT, endUT, orbit.period, p.Hyperbolic, orbit.semiMajorAxis, orbit.eccentricity);
            if (p.Plan.Draw != MapLineGroups.MapArcDraw.Sample)
            {
                p.Outcome = ArcClipOutcome.Stock;
                return p;
            }

            // The OrbitDriver is normally seeded with the RAW recorded epoch (GhostOrbitIconDrivePatch
            // drives it at effUT = liveUT - shift), but the stored arc bounds are in the LIVE frame.
            // Map them back to the recorded clock so the eccentric-anomaly arc shape is computed in
            // the SAME frame the icon is driven in, keeping the line and the marker in exact
            // lockstep on arbitrarily short arcs. shift is 0 (identity) off the loop path.
            //
            // Director-drive (unconditional since 8e S4): GhostOrbitIconDrivePatch instead bakes the
            // loop shift INTO the epoch (SeedAndDriveLive) so the orbit evaluates the recorded phase at
            // the LIVE clock. In that mode the eccentric-anomaly bounds must use the LIVE UTs directly
            // (no effUT remap), so the clipped arc matches the icon's live-clock phase. Mirror the same
            // gate + fresh-seed test the icon-drive patch used so the two stay consistent this frame.
            // Without a seed the orbit's own epoch decides, as in the icon drive.
            double arcShift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            bool arcLiveClock = Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, frame)
                || GhostMapPresence.IsOrbitOnLiveClock(pid, orbit.epoch);
            p.FromRaw = arcLiveClock ? p.Plan.FromUT : GhostMapPresence.MapLiveUTToEffUT(p.Plan.FromUT, arcShift);
            p.ToRaw = arcLiveClock ? p.Plan.ToUT : GhostMapPresence.MapLiveUTToEffUT(p.Plan.ToUT, arcShift);
            p.Outcome = ArcClipOutcome.Sample;
            return p;
        }

        /// <summary>
        /// Will the Prefix clip <paramref name="pid"/>'s line if stock draws it this frame? Asked by the placement pass
        /// (execution order -45) before stock draws (order 0), from the same plan the Prefix samples
        /// (<see cref="PlanArcClip"/>) and the sampler's own anomaly test, so the answer is the
        /// Prefix's. Stock recomputes the spline (and so runs the Prefix) only in
        /// <c>REDRAW_AND_RECALCULATE</c> (decompiled <c>OrbitRendererBase.DrawOrbit</c>), the mode
        /// the renderer will draw in, <paramref name="drawModeAtStock"/>, and only while the zoom fade
        /// has not taken the line's opacity to 0; the caller reads the fade itself
        /// (<see cref="GhostStockLineRule.HeldFadedOut"/>). <paramref name="sampleBufferLength"/> is the length
        /// of the renderer's <c>OrbitPoints</c> buffer, which stock allocates in
        /// <c>OrbitRendererBase.Start</c>: the sampler refuses a buffer shorter than two points and
        /// the Prefix then hands the line to stock unclipped, so the prediction refuses it too.
        /// </summary>
        internal static bool PredictClipThisFrame(
            uint pid, Orbit orbit, double currentUT, int frame, OrbitRendererBase.DrawMode drawModeAtStock,
            int sampleBufferLength)
        {
            if (drawModeAtStock != OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE
                || sampleBufferLength < 2)
                return false;
            ArcClipPlan p = PlanArcClip(pid, orbit, currentUT, frame);
            return p.Outcome == ArcClipOutcome.Sample
                && OrbitArcSampler.TryResolveArcAnomalies(orbit, p.FromRaw, p.ToRaw, out _, out _, out _);
        }

        // The frame each ghost's line was last clipped by the Prefix: the line Postfix reads it to
        // hold a conic that dips under the ground when no clip ran this frame. Stale entries are
        // harmless (a frame compare); dropped on a scene change by the placement pass.
        private static readonly Dictionary<uint, int> lastClipFrames = new Dictionary<uint, int>();

        /// <summary>Did the Prefix clip <paramref name="pid"/>'s line on <paramref name="frame"/>?</summary>
        internal static bool WasClippedOnFrame(uint pid, int frame)
        {
            return lastClipFrames.TryGetValue(pid, out int clipped) && clipped == frame;
        }

        /// <summary>Drops every clip stamp (a scene change).</summary>
        internal static void ClearClipStamps()
        {
            lastClipFrames.Clear();
        }

        internal static void ResetClipStampsForTesting()
        {
            lastClipFrames.Clear();
        }

        /// <summary>In-game test seam: runs the Prefix on <paramref name="renderer"/> as stock's
        /// <c>UpdateSpline</c> would this frame; true when it handed the line to stock.</summary>
        internal static bool RunPrefixForTesting(OrbitRendererBase renderer)
        {
            return Prefix(renderer);
        }

        // Runs inside stock's per-renderer UpdateSpline: timed as the FrameProbe's orbit arc
        // section (one bool read while no probe window is open).
        static bool Prefix(OrbitRendererBase __instance)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                return PrefixCore(__instance);
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.OrbitArc, frameCostT0);
            }
        }

        private static bool PrefixCore(OrbitRendererBase __instance)
        {
            if (__instance.vessel == null) return true;
            uint pid = __instance.vessel.persistentId;
            if (!GhostMapPresence.IsGhostMapVessel(pid)) return true;
            double currentUT = Planetarium.GetUniversalTime();
            int frame = Time.frameCount;
            Orbit orbit = __instance.driver?.orbit;
            ArcClipPlan clip = PlanArcClip(pid, orbit, currentUT, frame);
            if (clip.Outcome == ArcClipOutcome.NoBounds)
            {
                LogNoBounds(pid);
                return true;
            }
            if (clip.Outcome == ArcClipOutcome.NoOrbit || clip.Outcome == ArcClipOutcome.Parabolic)
                return true;

            bool hyperbolic = clip.Hyperbolic;
            string recordingId = clip.RecordingId;
            MapLineGroups.RunArcAnswer answer = clip.Answer;
            MapLineGroups.ArcDrawPlan plan = clip.Plan;
            NoteArcFallback(pid, recordingId, plan.FallbackReason);
            if (plan.StayNotLive)
                LogArcStayNotLive(pid, recordingId, answer.StaySma, orbit.semiMajorAxis, answer.StayEcc, orbit.eccentricity);
            if (clip.Outcome != ArcClipOutcome.Sample)
            {
                if (plan.LogFullStay)
                    LogArcFullStay(pid, recordingId, plan.ToUT - plan.FromUT, orbit.period);
                return true; // stock draws the complete ellipse
            }
            double startUTRaw = clip.FromRaw;
            double endUTRaw = clip.ToRaw;

            // Sample the open arc via the shared OrbitArcSampler (the single copy of this
            // eccentric-anomaly clip math, shared with the forward-arc renderer). Behaviour is
            // byte-identical to the inlined block this replaced: same EccentricAnomalyAtUT bounds,
            // same NaN-fall-through-to-stock, same elliptical-only periapsis wraparound, same
            // 180-sample open sweep into the stock OrbitPoints buffer. A full revolution is the
            // plan's stock draw above; the caller owns the scaled-space conversion, the draw-range,
            // and the diagnostic log below.
            var orbitPoints = __instance.OrbitPoints;
            OrbitArcSampler.ArcSampleResult arc =
                OrbitArcSampler.SampleSegmentArc(orbit, startUTRaw, endUTRaw, orbitPoints);
            if (!arc.Sampled) return true; // degenerate / parabolic / out-of-validity → stock

            double fromE = arc.FromE;
            double toE = arc.ToE;
            int count = arc.Count;

            // Convert to scaled space and set draw range (open arc, no loop closing)
            var line = __instance.OrbitLine;
            ScaledSpace.LocalToScaledSpace(orbitPoints, line.points3);

            // Defensive: zero the stale closing point (index 180) and set draw range
            if (line.points3.Count > count)
                line.points3[count] = line.points3[count - 1];
            line.drawStart = 0;
            line.drawEnd = count - 1; // 179 — open arc, same as stock hyperbolic

            // Diagnostic: compute altitude at arc endpoints for verification. The conic radius
            // formula differs by orbit type: r = sma*(1 - ecc*cos(E)) is the ELLIPTICAL form;
            // a hyperbola uses r = sma*(1 - ecc*cosh(H)). ArcAnomalyMath.EndpointRadius dispatches
            // on the hyperbolic flag so the log-only altitude is sane for both. (sma<0 for a
            // hyperbola, so r stays positive.)
            double bodyRadius = orbit.referenceBody != null ? orbit.referenceBody.Radius : 0;
            double startR = ArcAnomalyMath.EndpointRadius(orbit.semiMajorAxis, orbit.eccentricity, fromE, hyperbolic);
            double endR = ArcAnomalyMath.EndpointRadius(orbit.semiMajorAxis, orbit.eccentricity, toE, hyperbolic);

            // Built only on a frame it prints (ArcClipFormatter).
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimitedComposed(Tag, ArcLog(pid).ClipKey, new ArcClipLogState
                {
                    Pid = pid, Hyperbolic = hyperbolic, FromE = fromE, ToE = toE,
                    StartAlt = startR - bodyRadius, EndAlt = endR - bodyRadius, BodyRadius = bodyRadius,
                    Ecc = orbit.eccentricity, Sma = orbit.semiMajorAxis, DrawEnd = line.drawEnd, Count = count,
                    Scene = HighLogic.LoadedScene, FromHead = plan.FromHead, ToGroup = plan.ToGroup,
                    FromUT = plan.FromUT, ToUT = plan.ToUT,
                }, ArcClipFormatter);

            if (drawnArcTapArmed)
                drawnArcClips[pid] = new DrawnArcClip { Frame = frame, StartUT = plan.FromUT, EndUT = plan.ToUT };
            lastClipFrames[pid] = frame;

            return false; // skip original UpdateSpline
        }

        // The arc lines' log state per map vessel pid (design-map-lines-by-section.md 7.1): the
        // composed rate-limit keys, built once per pid, and the last fallback reason printed, so
        // `Arc group fallback:` prints on a change of reason (or scene), not on a timer. Read and
        // written only with verbose logging on; log-only, cleared at ArcLogStateCap.
        private sealed class ArcLogState
        {
            internal string ClipKey;
            internal string FullStayKey;
            internal string NoBoundsKey;
            internal string StayNotLiveKey;
            internal readonly MapLineGroups.ArcFallbackPrintState Fallback = new MapLineGroups.ArcFallbackPrintState();
        }

        private const int ArcLogStateCap = 512;
        private static readonly Dictionary<uint, ArcLogState> arcLogStates = new Dictionary<uint, ArcLogState>();

        private static ArcLogState ArcLog(uint pid)
        {
            if (arcLogStates.TryGetValue(pid, out ArcLogState st)) return st;
            if (arcLogStates.Count >= ArcLogStateCap) arcLogStates.Clear();
            string id = pid.ToString(System.Globalization.CultureInfo.InvariantCulture);
            st = new ArcLogState
            {
                ClipKey = ParsekLog.ComposeKey(Tag, id),
                FullStayKey = ParsekLog.ComposeKey(Tag, "fullstay-" + id),
                NoBoundsKey = ParsekLog.ComposeKey(Tag, "nobounds-" + id),
                StayNotLiveKey = ParsekLog.ComposeKey(Tag, "staynotlive-" + id),
            };
            arcLogStates[pid] = st;
            return st;
        }

        private struct ArcClipLogState
        {
            internal uint Pid;
            internal bool Hyperbolic;
            internal double FromE, ToE, StartAlt, EndAlt, BodyRadius, Ecc, Sma, FromUT, ToUT;
            internal int DrawEnd, Count;
            internal GameScenes Scene;
            internal bool FromHead, ToGroup;
        }

        // The anomaly the line is bounded by is the (hyperbolic) eccentric anomaly H for an open
        // arc and the eccentric anomaly E for an ellipse; logged under the same fields. The
        // clipFrom / clipTo tokens and their UTs are the window actually sampled.
        private static readonly Func<ArcClipLogState, string> ArcClipFormatter = s => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Arc clip pid={0} hyperbolic={1} fromE={2:F3} toE={3:F3} arc={4:F1}deg " +
            "startAlt={5:F0} endAlt={6:F0} bodyR={7:F0} ecc={8:F4} sma={9:F0} " +
            "drawEnd={10} pts={11} scene={12} clipFrom={13} clipTo={14} clipFromUT={15:F1} clipToUT={16:F1}",
            s.Pid, s.Hyperbolic, s.FromE, s.ToE, (s.ToE - s.FromE) * (180.0 / Math.PI),
            s.StartAlt, s.EndAlt, s.BodyRadius, s.Ecc, s.Sma, s.DrawEnd, s.Count, s.Scene,
            s.FromHead ? "head" : "segment", s.ToGroup ? "group" : "segment", s.FromUT, s.ToUT);

        private struct FullStayLogState
        {
            internal uint Pid;
            internal string RecordingId;
            internal double Span, Period;
            internal GameScenes Scene;
        }

        private static readonly Func<FullStayLogState, string> FullStayFormatter = s => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Arc full stay: pid={0} rec={1} span={2:F1} period={3:F1} scene={4}",
            s.Pid, s.RecordingId ?? "-", s.Span, s.Period, s.Scene);

        private struct StayNotLiveLogState
        {
            internal uint Pid;
            internal string RecordingId;
            internal double StaySma, LiveSma, StayEcc, LiveEcc;
            internal GameScenes Scene;
        }

        private static readonly Func<StayNotLiveLogState, string> StayNotLiveFormatter = s => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Arc stay not live: pid={0} rec={1} staySma={2:F0} liveSma={3:F0} stayEcc={4:F5} liveEcc={5:F5} scene={6}",
            s.Pid, s.RecordingId ?? "-", s.StaySma, s.LiveSma, s.StayEcc, s.LiveEcc, s.Scene);

        private struct NoBoundsLogState
        {
            internal uint Pid;
            internal GameScenes Scene;
        }

        private static readonly Func<NoBoundsLogState, string> NoBoundsFormatter = s => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Ghost pid={0} has NO orbit bounds \u2014 stock full ellipse (scene={1})", s.Pid, s.Scene);

        /// <summary>`Arc full stay:` (7.1): a stay drawn whole though its stored span is under one
        /// period. Rate-limited per pid; builds nothing on a frame it does not print.</summary>
        private static void LogArcFullStay(uint pid, string recordingId, double span, double period)
        {
            if (!ParsekLog.IsVerboseEnabled) return;
            ParsekLog.VerboseRateLimitedComposed(Tag, ArcLog(pid).FullStayKey, new FullStayLogState
            {
                Pid = pid, RecordingId = recordingId, Span = span, Period = period, Scene = HighLogic.LoadedScene,
            }, FullStayFormatter);
        }

        /// <summary>`Arc stay not live:` (7.1): the forward pass counted the stay as drawn whole,
        /// but the live orbit is another conic, so this frame's line is clipped instead.
        /// Rate-limited per pid; builds nothing on a frame it does not print.</summary>
        private static void LogArcStayNotLive(uint pid, string recordingId, double staySma, double liveSma,
            double stayEcc, double liveEcc)
        {
            if (!ParsekLog.IsVerboseEnabled) return;
            ParsekLog.VerboseRateLimitedComposed(Tag, ArcLog(pid).StayNotLiveKey, new StayNotLiveLogState
            {
                Pid = pid, RecordingId = recordingId, StaySma = staySma, LiveSma = liveSma,
                StayEcc = stayEcc, LiveEcc = liveEcc, Scene = HighLogic.LoadedScene,
            }, StayNotLiveFormatter);
        }

        private static void LogNoBounds(uint pid)
        {
            if (!ParsekLog.IsVerboseEnabled) return;
            ParsekLog.VerboseRateLimitedComposed(Tag, ArcLog(pid).NoBoundsKey,
                new NoBoundsLogState { Pid = pid, Scene = HighLogic.LoadedScene }, NoBoundsFormatter);
        }

        /// <summary>`Arc group fallback:` (7.1): printed when a pid's fallback reason changes (or
        /// the scene does), under a 5 s floor per pid (<see cref="MapLineGroups.DecideArcFallbackPrint"/>);
        /// a return to no fallback is remembered silently.</summary>
        private static void NoteArcFallback(uint pid, string recordingId, string reason)
        {
            if (!ParsekLog.IsVerboseEnabled) return;
            GameScenes scene = HighLogic.LoadedScene;
            if (!MapLineGroups.DecideArcFallbackPrint(ArcLog(pid).Fallback, reason, (int)scene, ParsekLog.LogClockSeconds()))
                return;
            ParsekLog.Verbose(Tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Arc group fallback: pid={0} rec={1} reason={2} scene={3}",
                pid, recordingId ?? "-", reason, scene));
        }
    }
}
