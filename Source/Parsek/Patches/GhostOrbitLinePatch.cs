using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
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
            if (GhostMapPresence.IsGhostOrDroneVessel(__instance.persistentId))
                return false; // skip CheckKill entirely for ghost vessels and the far-watch drone
            return true;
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

        static bool Prefix(OrbitDriver __instance, bool setPosition, ref double ___updateUT)
        {
            if (__instance == null || __instance.vessel == null) return true;

            uint pid = __instance.vessel.persistentId;
            if (!GhostMapPresence.IsGhostMapVessel(pid)) return true;

            // Ghost map drivers are forward vessel drivers (reverse == false, vessel != null checked
            // above). This patch replicates only stock's "!reverse && vessel != null" SetPosition branch;
            // defer the reverse == true case to stock unchanged (the vessel == null / celestial-body-only
            // branch is already deferred by the null-vessel guard above).
            if (__instance.reverse) return true;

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
            if (Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, Time.frameCount))
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                ParsekLog.VerboseRateLimited("GhostOrbitIcon", "traced-suppress-" + pid,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Director TracedPath suppress pid={0} frame={1} (polyline owns the leg, proto icon hidden)",
                        pid, Time.frameCount),
                    1.0);
                // Bug 3 burn-seam instrumentation: the Director-traced suppress path is THE branch the
                // headline burn-seam teleport (rec 04177024, pid 413625158) traverses - the captured
                // KSP.log shows the stale window logging only "Director TracedPath suppress", never the
                // no-bounds branch below (which the icon-drive Prefix never reaches because this early
                // return pre-empts it). Stamp the suppression-ENTER here so the un-suppress EXIT (the
                // snap) fires correctly when the next frame re-establishes a StockConic drive below.
                EmitIconSuppressTransition(__instance, pid, suppressedThisFrame: true, currentUT: Planetarium.GetUniversalTime());
                return true;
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
                return true;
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

                return true;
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
                        if (GhostPlaybackLogic.IsDescentTransferMemberInLoiterGap(loiterUnit, rec, rawEffUT))
                        {
                            loiterCircleActive = true;
                            loiterCircleEffUT =
                                GhostPlaybackLogic.ClampTransferMemberHeadToLoiterGap(loiterUnit, rec, rawEffUT);
                            ParsekLog.VerboseRateLimited("GhostOrbitIcon", "loiter-circle-" + pid,
                                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Proto loiter-circle pid={0} member={1} rawEffUT={2:F1} wrappedEffUT={3:F1} "
                                    + "parkingConicEnd={4:F1} Tpark={5:F1} (icon circles parking conic instead "
                                    + "of freezing at deorbit point) scene={6}",
                                    pid, rec, rawEffUT, loiterCircleEffUT, loiterUnit.ParkingConicEndUT,
                                    loiterUnit.LoiterPeriodSeconds, HighLogic.LoadedScene),
                                1.0);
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
            ParsekLog.VerboseOnChange("GhostOrbitIcon",
                "icon-flip-" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                decision.Suppressed ? "S" : "V",
                () => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Icon source flip pid={0} suppressed={1} reason={2} liveUT={3:F1} driveUT={4:F1} " +
                    "shift={5:F1} window=[{6:F1},{7:F1}] scene={8}",
                    pid, decision.Suppressed, decision.Reason, currentUT, driveUT, shift,
                    startUT, endUT, HighLogic.LoadedScene));

            ParsekLog.VerboseRateLimited("GhostOrbitIcon", "drive-" + pid,
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Icon drive pid={0} reason={1} liveUT={2:F1} effUT/driveUT={3:F1} shift={4:F1} " +
                    "bounds=[{5:F1},{6:F1}] suppressed={7} scene={8}",
                    pid, decision.Reason, currentUT, driveUT, shift,
                    startUT, endUT, decision.Suppressed, HighLogic.LoadedScene),
                1.0);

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
            double propagateUT = driveUT;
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
                        Parsek.MapRender.StockConicTreatment.SeedAndDriveLive(
                            orbit, dirSeg, seedBody, shift, liveDriveUT);
                        propagateUT = liveDriveUT;
                        directorDriveActive = true;
                    }
                }
                ParsekLog.VerboseRateLimited("MapRender", "8a-drive-" + pid,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "8a director-drive pid={0} fresh={1} active={2} curFrame={3} liveDriveUT={4:F1} " +
                        "effDriveUT={5:F1} shift={6:F1} epoch+shift={7:F1} seedBody={8}",
                        pid, fresh, directorDriveActive, Time.frameCount, liveDriveUT, driveUT, shift,
                        directorDriveActive ? dirSeg.epoch + shift : double.NaN, dirBody ?? "-"),
                    1.0);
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
            if (double.IsNaN(pos.x))
                return true;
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
                Vector3d off = (QuaternionD)__instance.driverTransform.rotation * (Vector3d)v.localCoM;
                v.SetPosition(refBody.position + pos - off);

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
                // and this is a harmless no-op. SetPosition just placed the CoM at exactly
                // refBody.position + pos (the -off term is the CoM offset the root is shifted by, which
                // cancels), so write CoMD to that same point - identical to what CalculatePhysicsStats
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
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited("GhostOrbitIcon", "director-comd-refresh-summary",
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Director icon CoMD re-snap summary: refreshed={0} (cached CoMD set to "
                        + "refBody.position + orbitDriver.pos after the per-frame drive so GetWorldPos3D "
                        + "rides its line)",
                        directorIconCoMDRefreshCount),
                    5.0);

            // The per-frame icon-truth / icon-vs-line divergence / icon-jump diagnostics that used
            // to live here (PR #1003 follow-ups) were always-on, per-ghost, per-frame reads. They
            // are now subsumed by the gated MapRenderProbe (Tier-B body-orbit / line truth +
            // Tier-C icon-jump anomaly), behind the mapRenderTracing setting, so the steady-state
            // per-frame cost is gone from normal play. See docs/dev/design-map-ts-render-tracer.md.
            return false;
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
                    vesselPid, lineActive, drawIcons.ToString(), reason, windowCoverage, handoff);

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

            ParsekLog.VerboseOnChange(Tag,
                "pid-" + vesselPid.ToString(CultureInfo.InvariantCulture),
                BuildGhostOrbitLineDecisionStateKey(
                    lineActive,
                    drawIcons,
                    iconSuppressed,
                    reason,
                    hasBounds,
                    startUT,
                    endUT),
                FormatGhostOrbitLineDecision(
                    vesselPid,
                    reason,
                    lineActive,
                    drawIcons,
                    iconSuppressed,
                    belowAtmosphere,
                    hasBounds,
                    currentUT,
                    startUT,
                    endUT));
        }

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

        internal static void Postfix(OrbitRendererBase __instance)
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

            // Director TracedPath suppression (unconditional since 8e S4; Phase 5b re-routed it onto the
            // single intent-sourced selector IsTracedPathOwnedThisFrame), checked FIRST so it
            // pre-empts the polyline-owns / show branches deterministically. When the spine's
            // active segment for this ghost is a non-orbital leg, the polyline owns it:
            // kill the stock orbit line + proto icon so a show branch can't re-show them on the
            // per-frame gap-glide reseed orbit (the burn-seam icon teleport + the
            // orbit-line-active-while-polyline-owns flicker). Recomputed per frame, so the line/icon
            // re-show via the director-stockconic-visible branch the moment the next StockConic
            // segment starts.
            if (Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, Time.frameCount))
            {
                line.active = false;
                __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                LogOrbitLineDecision(
                    pid,
                    "director-traced-path-suppress",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere: false,
                    hasBounds: false,
                    Planetarium.GetUniversalTime(),
                    double.NaN,
                    double.NaN,
                    // THE handoff stamp, and the only one: this branch's own condition
                    // (IsTracedPathOwnedThisFrame) IS the measurement, so recording it is a positive
                    // fact about a real, permanent transition rather than a widened blink window. It
                    // deliberately does NOT stamp windowCoverage: this decision hides the line because
                    // the spine handed the leg to the polyline, NOT because the clock left the
                    // recording's rendered body-frame window, and conflating the two would let the
                    // window-transition exemption fire on a within-window suppress. See
                    // MapRenderTrace.ResolveTracedPathHandoffExempt
                    // (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE).
                    handoff: MapRenderTrace.LineHandoffKind.TracedPathOwned);
                return;
            }

            // Polyline ownership (PR #970): while the map-view trajectory polyline
            // draws this recording's CURRENT non-orbital leg, hide the orbit LINE so
            // the two visuals do not overlap (and the orbit does not churn under
            // warp). Keep the renderer ENABLED (do NOT touch orbitRenderer.enabled)
            // so this Postfix keeps running every frame and re-shows the line
            // automatically once the polyline relinquishes the phase. line.active is
            // the real visibility control (same idiom as the atmosphere / out-of-
            // bounds suppression below). Works identically in flight and the Tracking
            // Station because it is driven by the renderer's own LateUpdate, not the
            // orbit-updater cadence. Distinct from the Director TracedPath suppress
            // above: this keys on the ACTUAL polyline draw, which includes the
            // fenced Driver-direct legs the Director classifies StockConic (the
            // re-aim "bridge" legs - RETAINED at 5b), so the proto line can never
            // double-draw under a drawn leg (the polyline-orbit-overlap oracle
            // invariant).
            if (GhostMapPresence.IsPolylineOwningGhostPhase(pid))
            {
                // Stamp the "polyline owning" real-time clock so the no-bounds branch (below)
                // can defer the icon-show for a short grace after the polyline releases. Without
                // this defer the stock orbit icon would appear at the OrbitDriver's STALE mesh
                // transform (the pre-polyline segment's endpoint - e.g. the parking-orbit endpoint
                // before the orbit-raise gap) for the ~0.5s between polyline release and the next
                // seg-drive dispatcher tick, which is the visible "icon teleported far away to the
                // wrong position on the loiter orbit" symptom from the playtest. Stamping every
                // frame the polyline owns means the grace measures time-since-RELEASE precisely.
                // The ParsekUI labeled-marker draw reads the same stamp (via
                // IsPolylineRecentlyOwningGhostPhase) to prefer the trajectory-derived position
                // through the same window, so this stamp is a KEPT mechanism.
                GhostMapPresence.StampPolylineOwning(pid);

                // Hide the orbit line AND the proto-vessel icon, and mark the icon
                // suppressed (same as the below-atmosphere branch). During a
                // non-orbital phase the proto orbit is meaningless and
                // GhostOrbitIconDrivePatch already suppresses the icon off-arc,
                // which makes ClassifyAtmosphericMarkerSkip draw the non-proto
                // trajectory marker. Leaving the proto icon as OBJ here would draw
                // BOTH the proto icon and the non-proto marker (the overlapping
                // icons seen in playtest), so the proto icon is hidden and the
                // non-proto marker is the sole position indicator for the phase.
                // Renderer stays enabled, so this re-shows next frame once the
                // polyline relinquishes (visible-body-frame / terminal branches
                // restore OBJ/ALL + remove the suppression).
                line.active = false;
                __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                LogOrbitLineDecision(
                    pid,
                    "polyline-owns-phase",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere: false,
                    hasBounds: false,
                    Planetarium.GetUniversalTime(),
                    double.NaN,
                    double.NaN);
                return;
            }

            // Below-atmosphere icon floor (KEPT permanent fallback, the 8f reassessment): below the
            // atmosphere boundary a Keplerian orbit is meaningless (drag makes it flicker wildly),
            // and the ghostsWithSuppressedIcon add here is the ONLY marker signal for a
            // below-atmosphere ghost (the Director's TracedPath / polyline-owns paths do not own
            // this case), so the trajectory-interpolated atmospheric marker takes over. Shared by
            // segment-based and terminal-orbit ghosts, and checked BEFORE the Director StockConic
            // show below so a driven conic dipping under the atmosphere still hides.
            CelestialBody body = __instance.driver?.referenceBody;
            bool belowAtmosphere = body != null && body.atmosphere
                && __instance.vessel.orbit != null
                && __instance.vessel.orbit.altitude < body.atmosphereDepth;

            // Body-frame bounds (the run of consecutive same-body OrbitSegments around the playback
            // head): resolved once for the below-atmosphere log fields and the legacy-population
            // fallback below. Presence discriminates segment-based from terminal-orbit ghosts.
            double currentUT = Planetarium.GetUniversalTime();
            bool hasBodyFrameBounds = GhostMapPresence.TryGetBodyFrameOrbitBoundsForGhostVessel(
                pid, currentUT, out double startUT, out double endUT);

            if (belowAtmosphere)
            {
                line.active = false;
                __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                LogOrbitLineDecision(
                    pid,
                    hasBodyFrameBounds ? "below-atmosphere" : "terminal-below-atmosphere",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere,
                    hasBounds: hasBodyFrameBounds,
                    currentUT,
                    hasBodyFrameBounds ? startUT : double.NaN,
                    hasBodyFrameBounds ? endUT : double.NaN);
                return;
            }

            // Phase 5a - THE SPINE DECIDES (migration plan section 7 / 5a): a Director-driven
            // StockConic ghost shows its line HERE, sourced from the SAME fresh seed the icon-drive
            // Prefix bakes (StockConicTreatment.SeedAndDriveLive) and the arc-clip switches to live
            // bounds on - one decision source for icon, line, and show/hide. The legacy per-frame
            // line-visibility cascade that re-derived this decision from bounds/atmosphere/terminal
            // state was DELETED here (Phase 5a); the branches below this one serve ONLY populations
            // the Director does not drive. Gated on the applied segment bounds covering the live
            // clock: the arc-clip clips to those bounds and the icon-drive window-clamps on them, so
            // a fresh seed whose applied bounds lag the head must not re-show a stale clip range
            // (the legacy stale-segment contract, folded into this gate).
            bool haveAppliedBounds = GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                pid, currentUT, out double segStartUT, out double segEndUT);
            bool appliedBoundsCoverHead =
                haveAppliedBounds && currentUT >= segStartUT && currentUT <= segEndUT;
            if (appliedBoundsCoverHead
                && Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, Time.frameCount))
            {
                // The icon shows only where the drive put it: a fresh seed says which conic the Director
                // wants, not that this frame had a physics step to place the icon on it. The reveal drives
                // it here when none did, and the drive itself takes the pid out of the suppressed set.
                bool iconPlaced = EnsurePlacedForReveal(
                    __instance, pid, "director-stockconic-visible", currentUT);
                line.active = true;
                __instance.drawIcons = iconPlaced
                    ? OrbitRendererBase.DrawIcons.OBJ
                    : OrbitRendererBase.DrawIcons.NONE;
                LogOrbitLineDecision(
                    pid,
                    "director-stockconic-visible",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere,
                    hasBounds: true,
                    currentUT,
                    segStartUT,
                    segEndUT,
                    // LIT and provably INSIDE covered bounds: the branch is gated on
                    // appliedBoundsCoverHead, i.e. currentUT is within the applied segment's own
                    // range. The line-blink exemption needs this POSITIVE fact for the lit half of a
                    // toggle pair - "not stamped Outside" would wrongly admit terminal-visible, which
                    // is lit PAST the recorded window. See MapRenderTrace.ClassifyLineToggle.
                    windowCoverage: MapRenderTrace.RenderWindowCoverage.Inside);
                return;
            }

            // ---- RETAINED legacy fallback (Phase-5a re-scope) ----
            // Every branch below serves ONLY ghosts the Director does not drive this frame:
            //  - the per-active-segment re-aim skip (a DECLINED synodic window renders the recorded
            //    conic through the legacy seg-drive, with no Director seed by design - see
            //    ShadowRenderDriver.ShouldSkipReaimSegment),
            //  - terminal-orbit / endpoint-tail protos (no spine model: the Director emits Hidden
            //    past the recorded window while the parked terminal ellipse must keep rendering),
            //  - the seg-drive reseed lag and the no-bounds transients.
            // A Director-driven ghost always returned above, so these decisions are fallback-only.
            if (hasBodyFrameBounds)
            {
                bool pastEnd = currentUT > endUT;
                bool beforeStart = currentUT < startUT;
                if (pastEnd || beforeStart)
                {
                    // Layer B (re-aim descent parking-conic LINE HOLD): a descent-trigger TRANSFER member in the
                    // captureShift loiter gap holds its FULL parking ellipse drawn through the whole loiter (the
                    // seg-6 deorbit-arc window AND the post-seg-6 gap) until the live descent trigger fires - even
                    // though the LIVE currentUT is past the parking conic's live-UT upper bound. The map-presence
                    // reseed sites stamp the per-pid hold while the loiter-gap predicate is true and clear it the
                    // instant it goes false (descent fired / loop wrapped), so the hold's deadline IS the trigger
                    // UT and the line retires cleanly the same frame the descent set takes over. PAST-END ONLY:
                    // below-atmosphere (handled above) / before-start still retire. Retained as a belt-and-
                    // suspenders override: when the spine keeps the parking-conic seed fresh through the loiter
                    // gap (the span clock's ClampTransferMemberHeadToLoiterGap wrap), the director branch above
                    // already holds the line and this never fires.
                    bool holdActive =
                        GhostMapPresence.TryGetParkingConicLineHold(pid, currentUT, out _);
                    if (ShouldHoldParkingConicLine(
                            pastEnd, belowAtmosphere: false, beforeStart, holdActive,
                            IsOrbitFiniteElliptical(__instance.vessel?.orbit)))
                    {
                        // Place a hidden icon before showing it, as in the director branch. The result
                        // is not read: the hold shows the icon whatever the drive decides (in the
                        // Tracking Station the drive has no loop units and clamps it to the parking
                        // conic's end), so only the stale stock placement is ruled out here.
                        EnsurePlacedForReveal(
                            __instance, pid, "parking-conic-loiter-hold", currentUT);
                        line.active = true;
                        __instance.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
                        GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
                        LogOrbitLineDecision(
                            pid,
                            "parking-conic-loiter-hold",
                            line.active,
                            __instance.drawIcons,
                            GhostMapPresence.IsIconSuppressed(pid),
                            belowAtmosphere: false,
                            hasBounds: true,
                            currentUT,
                            startUT,
                            endUT,
                            // LIT, and OUTSIDE the window - this branch is only reachable under
                            // pastEnd || beforeStart. Load-bearing for the line-blink exemption rather
                            // than bookkeeping: this is the ONE decision that holds the line lit out
                            // there, so a toggle pair that pivots on it has NOTHING inside the window
                            // and is a real on-screen flash. Stamping Outside (not Inside, and not
                            // Unknown) is what makes ResolveWindowTransitionExempt decline it from
                            // both edges.
                            windowCoverage: MapRenderTrace.RenderWindowCoverage.Outside);
                        return;
                    }

                    line.active = false;
                    __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                    LogOrbitLineDecision(
                        pid,
                        pastEnd ? "past-body-frame-end" : "before-body-frame-start",
                        line.active,
                        __instance.drawIcons,
                        GhostMapPresence.IsIconSuppressed(pid),
                        belowAtmosphere,
                        hasBounds: true,
                        currentUT,
                        startUT,
                        endUT,
                        // THE window-exit OFF. The enclosing branch condition IS the measurement
                        // (pastEnd || beforeStart against the body-frame bounds), so the darkness is
                        // "there is no recorded arc at this clock", not a flicker. This is the dark
                        // half the line-blink exemption is built on - see
                        // MapRenderTrace.ClassifyLineToggle.
                        windowCoverage: MapRenderTrace.RenderWindowCoverage.Outside);
                    return;
                }

                // Stale-segment guard: the per-frame orbit reseed lags the head by up to
                // the refresh interval (~0.5 s), so right after a propulsive->orbital
                // handoff the proto-vessel still carries the PREVIOUS segment's orbit
                // elements for a moment. The body-frame bounds above span consecutive
                // same-body segments, so the line would otherwise re-show that STALE
                // (pre-burn) arc until the reseed catches up (the "old orbit then the
                // correct one" handoff flicker). Keep the line hidden (the always-on
                // trajectory polyline / non-proto marker covers the gap) until the APPLIED
                // SEGMENT bounds actually cover the head, so only the correct orbit is ever
                // drawn.
                if (haveAppliedBounds && !appliedBoundsCoverHead)
                {
                    line.active = false;
                    __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                    GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                    LogOrbitLineDecision(
                        pid,
                        "stale-segment-awaiting-reseed",
                        line.active,
                        __instance.drawIcons,
                        GhostMapPresence.IsIconSuppressed(pid),
                        belowAtmosphere,
                        hasBounds: true,
                        currentUT,
                        segStartUT,
                        segEndUT);
                    return;
                }

                // Inside a body frame, above atmosphere: show line + vessel icon only
                // (no Ap/Pe/AN/DN). The arc shape itself follows the per-segment orbit
                // via GhostOrbitArcPatch, so the visible line continuously redraws when
                // the orbit driver retargets at each segment transition — but line.active
                // stays True, so the user never sees the line blink off mid-body-frame.
                //
                // The icon shows only where the drive put it (see the director branch). Without applied
                // bounds the drive defers to stock every step and never takes the pid out of the
                // suppressed set, so that population keeps stock's placement.
                bool iconPlaced = true;
                if (haveAppliedBounds)
                    iconPlaced = EnsurePlacedForReveal(
                        __instance, pid, "visible-body-frame", currentUT);
                else
                    GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
                line.active = true;
                __instance.drawIcons = iconPlaced
                    ? OrbitRendererBase.DrawIcons.OBJ
                    : OrbitRendererBase.DrawIcons.NONE;
                LogOrbitLineDecision(
                    pid,
                    "visible-body-frame",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere,
                    hasBounds: true,
                    currentUT,
                    startUT,
                    endUT,
                    // LIT and provably INSIDE the body-frame window: control only reaches here after
                    // the pastEnd || beforeStart block returned, so currentUT is within
                    // [startUT, endUT]. The lit half's positive fact - see ClassifyLineToggle.
                    windowCoverage: MapRenderTrace.RenderWindowCoverage.Inside);
                return;
            }

            // Non-segment ghosts (terminal orbits): no seg-drive bounds at all.
            // Post-polyline-release icon grace: the trajectory polyline just released ownership
            // of this ghost's non-orbital phase (within PolylineReleaseGraceSeconds, stamped each
            // frame the polyline-owns branch above fired). The seg-drive dispatcher runs on a
            // ~0.5s cadence so the next orbital segment has NOT been applied yet, which means
            // the OrbitDriver mesh transform is still at the pre-polyline segment's endpoint
            // (e.g. the parking-orbit endpoint before the orbit-raise gap). Showing the stock
            // orbit icon now (drawIcons=ALL) would draw it at that stale position - the visible
            // "icon teleported far away to the wrong position on the loiter orbit" playtest
            // seam. Defer the icon-show until seg-drive applies. The orbit LINE is ALSO held off
            // here: with no fresh segment applied yet (hasBounds is false in this terminal
            // branch), the renderer still holds the PREVIOUS segment's ellipse, so re-enabling
            // the line would briefly redraw that stale ellipse (the parking circle flashing for
            // ~0.3-0.5s before the loiter line appears - the "glimpse of another circular orbit
            // before the loiter" playtest report). A hidden line for the few grace frames until
            // seg-drive applies is strictly better than drawing the wrong ellipse; the trajectory
            // polyline already covered the visual through the non-orbital phase. On the next tick,
            // seg-drive applies, bounds return, and the director / visible-body-frame branches
            // (above) fire with the fresh loiter orbit, so line + icon show in the right place.
            bool postPolylineReleaseGrace =
                GhostMapPresence.IsPolylineRecentlyOwningGhostPhase(pid, PolylineReleaseGraceSeconds)
                && !GhostMapPresence.IsPolylineOwningGhostPhase(pid);
            if (postPolylineReleaseGrace)
            {
                line.active = false;
                __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                LogOrbitLineDecision(
                    pid,
                    "post-polyline-release-grace",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere,
                    hasBounds: false,
                    currentUT,
                    double.NaN,
                    double.NaN);
                return;
            }

            // Director no-bounds suppression: a director-tracked ghost only reaches this
            // terminal (no-bounds) branch transiently, when the legacy gap-glide cleared its segment
            // bounds at a loiter->burn transition and reseeded a phantom eccentric orbit. Showing it
            // here (ALL) is the residual icon teleport. Suppress instead - the Director re-shows the
            // icon via the StockConic / visible-body-frame path once bounds return (the hyperbolic).
            if (Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(pid, Time.frameCount))
            {
                line.active = false;
                __instance.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                LogOrbitLineDecision(
                    pid,
                    "director-terminal-suppress",
                    line.active,
                    __instance.drawIcons,
                    GhostMapPresence.IsIconSuppressed(pid),
                    belowAtmosphere,
                    hasBounds: false,
                    currentUT,
                    double.NaN,
                    double.NaN);
                return;
            }

            // Terminal-orbit population (not spine-modeled): a proto parked on its recording's
            // terminal ellipse past the recorded window. The Director emits Hidden for it
            // (OutsideWindow), but the parked ellipse must keep rendering - the tracking-station
            // fleet ghosts. Full stock icon set (ALL) as before. No reveal drive: without bounds the
            // drive defers to stock every step, hidden or shown, so stock's placement is the one the
            // icon always has here.
            line.active = true;
            __instance.drawIcons = OrbitRendererBase.DrawIcons.ALL;
            GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            LogOrbitLineDecision(
                pid,
                "terminal-visible",
                line.active,
                __instance.drawIcons,
                GhostMapPresence.IsIconSuppressed(pid),
                belowAtmosphere,
                hasBounds: false,
                currentUT,
                double.NaN,
                double.NaN);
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

        static bool Prefix(OrbitRendererBase __instance)
        {
            if (__instance.vessel == null) return true;
            uint pid = __instance.vessel.persistentId;
            if (!GhostMapPresence.IsGhostMapVessel(pid)) return true;
            double currentUT = Planetarium.GetUniversalTime();
            if (!GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                pid, currentUT, out double startUT, out double endUT))
            {
                LogNoBounds(pid);
                return true;
            }

            Orbit orbit = __instance.driver?.orbit;
            if (orbit == null) return true;

            // Hyperbolic (ecc>=1) escape/flyby segments take the open-arc clip below: the same
            // eccentric-anomaly bounds + stock sampler as the ellipse, minus the three
            // periodicity-only steps (full-period early-return, periapsis wraparound, elliptical
            // radius diagnostic). Verified hyperbolic-safe against the stock Orbit API
            // (EccentricAnomalyAtUT -> solveEccentricAnomalyHyp, GetTrueAnomaly sinh/cosh branch,
            // getPositionFromEccAnomalyWithSemiMinorAxis ecc>1 branch). ecc==1 (parabolic) is a
            // degenerate edge the stock sampler returns the origin for; route it to stock instead.
            bool hyperbolic = orbit.eccentricity > 1.0;
            if (orbit.eccentricity >= 1.0 && !hyperbolic)
                return true; // exactly-parabolic, let stock handle

            // Map lines by section (design-map-lines-by-section.md 3.3, step 6): the forward run's
            // stored answer shapes the line, as one pure decision (MapLineGroups.DecideGhostArcDraw).
            // A stay the forward pass counted as drawn whole is stock's full ellipse while the live
            // orbit is the conic its stay test read (a map vessel can carry its creation seed or the
            // previous conic until the map lifecycle replaces it; that frame is clipped instead);
            // a line stored over a period or more is stock's full ellipse (today's rule); any other line samples
            // the plan's window, from the head to the group's stop for a grouped conic, today's
            // segment span on a fallback or with no answer this frame. Everything below reads the
            // plan, never the bounds again, so the sampled window, the log and the tap agree.
            string recordingId = GhostMapPresence.FindRecordingIdByVesselPid(pid);
            MapLineGroups.RunArcAnswer answer =
                Parsek.Display.GhostTrajectoryPolylineRenderer.Driver.GetRunArcAnswer(recordingId, Time.frameCount);
            MapLineGroups.ArcDrawPlan plan = MapLineGroups.DecideGhostArcDraw(pid,
                Parsek.Display.GhostTrajectoryPolylineRenderer.ReadArcPidFacts(pid), answer, currentUT,
                startUT, endUT, orbit.period, hyperbolic, orbit.semiMajorAxis, orbit.eccentricity);
            NoteArcFallback(pid, recordingId, plan.FallbackReason);
            if (plan.StayNotLive)
                LogArcStayNotLive(pid, recordingId, answer.StaySma, orbit.semiMajorAxis, answer.StayEcc, orbit.eccentricity);
            if (plan.Draw != MapLineGroups.MapArcDraw.Sample)
            {
                if (plan.LogFullStay)
                    LogArcFullStay(pid, recordingId, plan.ToUT - plan.FromUT, orbit.period);
                return true; // stock draws the complete ellipse
            }

            // The OrbitDriver is normally seeded with the RAW recorded epoch (GhostOrbitIconDrivePatch
            // drives it at effUT = liveUT - shift), but the stored arc bounds are in the LIVE frame.
            // Map them back to the recorded clock so the eccentric-anomaly arc shape is computed in
            // the SAME frame the icon is driven in — keeping the line and the marker in exact
            // lockstep on arbitrarily short arcs. shift is 0 (identity) off the loop path.
            //
            // Director-drive (unconditional since 8e S4): GhostOrbitIconDrivePatch instead bakes the
            // loop shift INTO the epoch (SeedAndDriveLive) so the orbit evaluates the recorded phase at
            // the LIVE clock. In that mode the eccentric-anomaly bounds must use the LIVE UTs directly
            // (no effUT remap), so the clipped arc matches the icon's live-clock phase. Mirror the same
            // gate + fresh-seed test the icon-drive patch used so the two stay consistent this frame.
            double arcShift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            bool arcDirectorDrive = Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, Time.frameCount);
            double startUTRaw = arcDirectorDrive ? plan.FromUT : GhostMapPresence.MapLiveUTToEffUT(plan.FromUT, arcShift);
            double endUTRaw = arcDirectorDrive ? plan.ToUT : GhostMapPresence.MapLiveUTToEffUT(plan.ToUT, arcShift);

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
                drawnArcClips[pid] = new DrawnArcClip { Frame = Time.frameCount, StartUT = plan.FromUT, EndUT = plan.ToUT };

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
