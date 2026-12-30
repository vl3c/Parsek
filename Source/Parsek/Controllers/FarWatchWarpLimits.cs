using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The inputs of stock's on-rails warp limit, taken from the WATCHED GHOST (or the player
    /// ship when no ghost is watched) instead of the active drone (design-far-watch.md 8.4).
    /// Plain values; the live gatherer is in <see cref="FarWatchController"/>.
    /// </summary>
    internal struct FarWatchWarpInputs
    {
        internal int TargetRateIndex;
        internal bool LookAhead;
        internal TimeWarp.MaxRailsRateMode Mode;
        internal double PeModeSurfaceMargin;
        internal float[] WarpRates;
        /// <summary>The body's <c>timeWarpAltitudeLimits</c>.</summary>
        internal float[] AltitudeLimits;
        internal int MaxPhysicsRateIndex;
        internal double FixedDeltaTime;
        internal double GThreshold;
        internal bool AnyLoadedEvaOnLadder;

        internal bool LandedOrSplashed;
        internal double SrfSpeedSq;
        internal double Altitude;
        internal double GeeForce;

        internal bool HasAtmosphere;
        internal double AtmosphereDepth;
        internal bool HasSolidSurface;
        /// <summary>PQS radiusMax - radius.</summary>
        internal double PqsMaxHeight;
        /// <summary>PQS meshVertMax.</summary>
        internal double PqsMeshVertMax;
        internal double BodyRadius;

        internal bool HasConic;
        internal FarWatchConic Conic;
        internal double NowUT;
    }

    /// <summary>The far watch's warp-mode step (8.4, <see cref="FarWatchWarpLimits.DecideWarpMode"/>).</summary>
    internal enum FarWatchWarpModeStep
    {
        NotOwned,
        Rails,
        RestoreRails,
        PlayerPhysics,
        Settling,
        Locked,
        ModifierHeld,
    }

    internal struct FarWatchWarpResult
    {
        internal int RateIndex;
        internal ClearToSaveStatus Reason;
        internal double MinPeAllowed;
    }

    /// <summary>
    /// Stock's <c>TimeWarp.getMaxOnRailsRateIdx</c> (decompiled 1.12.5, <c>TimeWarp.cs:1440</c> ff.)
    /// transcribed verbatim over plain inputs (report-only since the owner ruling of 2026-11-29:
    /// the far watch grants any rate and logs what stock would have allowed at the watched
    /// ghost), plus Parsek's far-watch ceiling over the return point (8.4). The stock
    /// pressure test (<c>GetPressure(alt) &gt; 0</c>) is read as "below the atmosphere top", which
    /// is where stock's pressure curve is positive. The SOI clamp at the end of stock's method needs
    /// a patched-conic solver, which neither the drone (detached) nor a ghost has, so it never
    /// applies here, exactly as it never applies to the drone.
    /// </summary>
    internal static class FarWatchWarpLimits
    {
        internal const double CeilingRealSeconds = 10.0;
        internal const double CameraDroneFloorBaseMeters = 20.0;
        internal const double MaxFloorMeters = 1000.0;

        /// <summary>
        /// The ghost's felt (non-gravitational) acceleration in g between two body-relative states
        /// <paramref name="dt"/> seconds apart, for stock's <c>geeForce &gt; GThreshold</c> test (8.4).
        /// Read from the change of the two coast invariants, the specific orbital energy and the
        /// angular momentum's magnitude, which gravity alone never changes: a coast reads 0 g
        /// however long the window (high warp), where a finite difference of the velocity minus
        /// the end point's gravity reads the gravity vector's turn over the window as g. Only
        /// magnitudes are compared, so a frame that rotates between the samples (KSP's inverse
        /// rotation) changes nothing. A burn along or across the path reads its acceleration; a
        /// purely radial push on a circular coast or a pure plane change changes neither invariant
        /// to first order and reads near 0 (they stay under stock's other limits).
        /// </summary>
        internal static double NonGravitationalGee(Vector3d r0, Vector3d v0, Vector3d r1, Vector3d v1, double mu, double dt)
        {
            if (!(dt > 0.0) || !(mu > 0.0))
                return 0.0;
            double rm0 = r0.magnitude, rm1 = r1.magnitude;
            if (!(rm0 > 0.0) || !(rm1 > 0.0) || double.IsInfinity(rm0) || double.IsInfinity(rm1))
                return 0.0;
            double e0 = v0.sqrMagnitude / 2.0 - mu / rm0;
            double e1 = v1.sqrMagnitude / 2.0 - mu / rm1;
            double vMean = (v0.magnitude + v1.magnitude) / 2.0;
            double rMean = (rm0 + rm1) / 2.0;
            double along = vMean > 1e-6 ? Math.Abs(e1 - e0) / (vMean * dt) : 0.0;
            double h0 = Vector3d.Cross(r0, v0).magnitude;
            double h1 = Vector3d.Cross(r1, v1).magnitude;
            double across = Math.Abs(h1 - h0) / (rMean * dt);
            double a = Math.Max(along, across);
            return double.IsNaN(a) || double.IsInfinity(a) ? 0.0 : a / StandardGravity;
        }

        internal const double StandardGravity = 9.80665;

        internal static FarWatchWarpResult EvaluateStock(FarWatchWarpInputs i)
        {
            var res = new FarWatchWarpResult { RateIndex = i.TargetRateIndex, Reason = ClearToSaveStatus.CLEAR };
            int tgt = i.TargetRateIndex;
            if (tgt <= 0)
            {
                res.RateIndex = tgt;
                return res;
            }
            if (i.AnyLoadedEvaOnLadder)
            {
                res.RateIndex = 0;
                res.Reason = ClearToSaveStatus.NOT_WHILE_ON_A_LADDER;
                return res;
            }
            if (i.LandedOrSplashed)
            {
                if (i.SrfSpeedSq > SlideSpeedSqThreshold)
                {
                    res.RateIndex = 0;
                    res.Reason = ClearToSaveStatus.NOT_WHILE_MOVING_OVER_SURFACE;
                    return res;
                }
                res.RateIndex = tgt;
                return res;
            }

            double terrainMax = 0.0, meshMax = 0.0;
            if (i.HasSolidSurface)
            {
                terrainMax = i.PqsMaxHeight;
                meshMax = i.PqsMeshVertMax;
            }
            double atmo = i.HasAtmosphere ? i.AtmosphereDepth : 0.0;
            double minPe = Math.Max(Math.Max(terrainMax, atmo), meshMax);
            res.MinPeAllowed = minPe;

            if (PressurePositive(i, i.Altitude))
            {
                res.RateIndex = 0;
                res.Reason = ClearToSaveStatus.NOT_IN_ATMOSPHERE;
                return res;
            }
            if (i.GeeForce > i.GThreshold)
            {
                res.RateIndex = 0;
                res.Reason = ClearToSaveStatus.NOT_UNDER_ACCELERATION;
                return res;
            }
            if (i.Mode == TimeWarp.MaxRailsRateMode.VesselAltitude
                && i.Altitude < Limit(i, tgt))
            {
                res.Reason = ClearToSaveStatus.NOT_WHILE_ABOUT_TO_CRASH;
                tgt = MaxRateForAltitude(i, i.Altitude);
            }
            if (i.LookAhead && tgt > i.MaxPhysicsRateIndex && i.HasConic && i.WarpRates != null && i.WarpRates.Length > 0)
            {
                if (tgt > i.WarpRates.Length - 1)
                    tgt = i.WarpRates.Length - 1;
                double dtFix = i.FixedDeltaTime;
                double timeToPe = FarWatchConicMath.TimeToPeriapsis(i.Conic, i.NowUT);
                if (double.IsNaN(timeToPe) || timeToPe < 0.0)
                    timeToPe = double.MaxValue;
                double peA = FarWatchConicMath.PeriapsisRadius(i.Conic) - i.BodyRadius;
                double alt = LookAheadAltitude(i, dtFix * i.WarpRates[tgt], timeToPe, peA);
                while (tgt > i.MaxPhysicsRateIndex && (PressurePositive(i, alt) || alt < 0.0))
                {
                    tgt--;
                    alt = LookAheadAltitude(i, dtFix * i.WarpRates[tgt], timeToPe, peA);
                    res.Reason = ClearToSaveStatus.NOT_IN_ATMOSPHERE;
                }
                if (i.Mode == TimeWarp.MaxRailsRateMode.PeAltitude
                    && !(peA > minPe + i.PeModeSurfaceMargin))
                {
                    while (tgt > i.MaxPhysicsRateIndex && alt < Limit(i, tgt))
                    {
                        tgt--;
                        alt = LookAheadAltitude(i, dtFix * i.WarpRates[tgt], timeToPe, peA);
                        res.Reason = ClearToSaveStatus.NOT_WHILE_ABOUT_TO_CRASH;
                    }
                }
            }
            res.RateIndex = tgt;
            return res;
        }

        /// <summary>
        /// Parsek's ceiling (8.4), the far watch's one warp limit (owner ruling 2026-11-29): the
        /// highest rate index whose rate leaves at least <see cref="CeilingRealSeconds"/> of real
        /// time before the return point and never crosses half the remaining time in one tick.
        /// The return point is the saved ship's, so the ceiling protects the real vessel, never
        /// the view. The whole ladder when there is no return point.
        /// </summary>
        internal static int CeilingRateIndex(float[] rates, double fixedDeltaTime, double nowUT, double returnUT)
        {
            if (rates == null || rates.Length == 0)
                return 0;
            double remaining = double.IsNaN(returnUT) ? double.PositiveInfinity : returnUT - nowUT;
            int best = 0;
            for (int k = 0; k < rates.Length; k++)
            {
                double r = rates[k];
                if (!double.IsPositiveInfinity(remaining))
                {
                    if (r * CeilingRealSeconds > remaining) break;
                    if (r * fixedDeltaTime > remaining / 2.0) break;
                }
                best = k;
            }
            return best;
        }

        /// <summary>The ceiling's binding cause for the overlay and the log: "return" or "none".</summary>
        internal static string DescribeCeiling(float[] rates, double nowUT, double returnUT, int ceilingIndex)
        {
            if (rates == null || ceilingIndex >= rates.Length - 1)
                return "none";
            return double.IsNaN(returnUT) ? "none" : "return";
        }

        /// <summary>The rule token of the far watch's warp-limit line: the asked rate is granted.</summary>
        internal const string AnyRateRule = "any-rate";

        /// <summary>
        /// The far watch's answer to stock's on-rails rate question (8.4, owner ruling
        /// 2026-11-29): the asked rate, clamped only into the ladder, with no reason.
        /// </summary>
        internal static FarWatchWarpResult GrantAnyRate(int targetRateIndex, int ladderLength)
        {
            int idx = targetRateIndex;
            if (ladderLength > 0 && idx > ladderLength - 1) idx = ladderLength - 1;
            if (idx < 0) idx = 0;
            return new FarWatchWarpResult { RateIndex = idx, Reason = ClearToSaveStatus.CLEAR };
        }

        /// <summary>
        /// True when stock's automatic warp-mode switch is refused (8.4): while the far watch owns
        /// the warp (HandoverOut and Following, <see cref="FarWatchController.OwnsWarp"/>), stock's
        /// switch to LOW reads the drone, never landed, in an atmosphere (the drone is built in
        /// the ship's air beside a landed ship), so it is refused and rails warp stays. A switch
        /// to HIGH, and every switch while the far watch does not own the warp, is stock's.
        /// </summary>
        internal static bool RefusesAutomaticModeSwitch(bool ownsWarp, bool toLow)
        {
            return ownsWarp && toLow;
        }

        /// <summary>
        /// True when a warp request is refused because the player's ship is being put back (8.4):
        /// from the hand-back's 1x drop until the landed ship has unpacked and stands. Warp raised in
        /// that time is physics warp over the unpack, and it throws a parked ship into the air. Only a
        /// raise is refused; the watch-end step sets 1x or carries the rate once the ship stands.
        /// Never for a ship that was not on the ground, nor for stock's own warp-to: that one ends
        /// silently when its raise fails at 1x, and the carry then flew past its target.
        /// </summary>
        internal static bool RefusesRaiseWhileShipReturns(FarWatchState state, bool shipOnGround, bool stockWarpTo,
            bool settleArmed, bool settleShipActive, int currentIndex, int requestedIndex)
        {
            if (requestedIndex <= currentIndex || !shipOnGround || stockWarpTo)
                return false;
            return state == FarWatchState.HandoverBack || state == FarWatchState.Teardown
                || (settleArmed && settleShipActive);
        }

        /// <summary>
        /// The far watch's warp-mode step for one physics tick (8.4, owner ruling 2026-11-29):
        /// stock's <c>TimeWarp.Update</c> leaves LOW (physics) warp only when the ACTIVE vessel
        /// reads zero static pressure, or is landed and still; the drone is never landed and in
        /// an atmosphere it reads pressure, so a LOW mode it is in never returns to rails. While
        /// the far watch owns the warp, LOW at rung 0 (1x) with the rate settled goes back to
        /// HIGH, as stock does in vacuum; a physics rung above 1x is the player's own (the
        /// modifier key, or the seam's <c>ladder=phys</c>) and stands; a TIMEWARP lock holds the
        /// step, as it holds stock's own mode logic. While stock's MODIFIER_KEY is held the LOW
        /// mode is the player's own request at 1x too (stock's <c>TimeWarp.Update</c> enters LOW
        /// for it every frame), so the restore waits for the key's release: restoring under it
        /// flipped the mode LOW / HIGH every frame, firing <c>onTimeWarpRateChanged</c> each time.
        /// </summary>
        internal static FarWatchWarpModeStep DecideWarpMode(bool ownsWarp, bool lowMode, int rateIndex,
            bool rateSettled, bool timeWarpLocked, bool modifierHeld)
        {
            if (!ownsWarp) return FarWatchWarpModeStep.NotOwned;
            if (!lowMode) return FarWatchWarpModeStep.Rails;
            if (rateIndex > 0) return FarWatchWarpModeStep.PlayerPhysics;
            if (modifierHeld) return FarWatchWarpModeStep.ModifierHeld;
            if (!rateSettled) return FarWatchWarpModeStep.Settling;
            if (timeWarpLocked) return FarWatchWarpModeStep.Locked;
            return FarWatchWarpModeStep.RestoreRails;
        }

        /// <summary>The <c>rails=</c> token of the warp-mode line.</summary>
        internal static string DescribeRails(FarWatchWarpModeStep step, bool restored)
        {
            switch (step)
            {
                case FarWatchWarpModeStep.Rails: return "allowed";
                case FarWatchWarpModeStep.RestoreRails: return restored ? "allowed" : "restore-refused";
                case FarWatchWarpModeStep.PlayerPhysics: return "player-physics";
                case FarWatchWarpModeStep.Settling: return "settling";
                case FarWatchWarpModeStep.Locked: return "held-by-lock";
                case FarWatchWarpModeStep.ModifierHeld: return "modifier-held";
                default: return "stock";
            }
        }

        /// <summary>
        /// The warp-mode line, logged once per change of step or mode:
        /// <c>far watch warp mode: drone situation=&lt;s&gt; stockMode=&lt;HIGH|LOW&gt;
        /// rails=&lt;allowed|player-physics|settling|held-by-lock|modifier-held|restore-refused&gt; step=&lt;step&gt;
        /// rateIndex=&lt;i&gt; context=&lt;tick|warptout&gt;</c>.
        /// </summary>
        internal static string FormatWarpModeLine(string droneSituation, string stockMode, FarWatchWarpModeStep step,
            bool restored, int rateIndex, string context)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "far watch warp mode: drone situation={0} stockMode={1} rails={2} step={3} rateIndex={4} context={5}",
                string.IsNullOrEmpty(droneSituation) ? "none" : droneSituation, stockMode,
                DescribeRails(step, restored), step, rateIndex.ToString(ic), context);
        }

        /// <summary>
        /// The far watch's warp-limit line: <c>warp limit source=&lt;ghost|ship|none&gt;
        /// rule=any-rate requested=&lt;r&gt; granted=&lt;r&gt; stockAtSource=&lt;r&gt;:&lt;reason&gt;</c>
        /// (or <c>stockAtSource=none</c> with no reading); the stock part is report-only.
        /// </summary>
        internal static string FormatAnyRateLine(string source, float requested, float granted,
            bool haveStockReading, float stockGrant, ClearToSaveStatus stockReason)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return FormatLimitLine(source, AnyRateRule, requested, granted)
                + (haveStockReading
                    ? " stockAtSource=" + stockGrant.ToString("0.##", ic) + ":" + stockReason
                    : " stockAtSource=none");
        }

        internal const double SlideSpeedSqThreshold = 0.09000000357627869;

        internal static bool PressurePositive(FarWatchWarpInputs i, double altitude)
        {
            return i.HasAtmosphere && altitude < i.AtmosphereDepth;
        }

        /// <summary>
        /// The drone's terrain floor (design-far-watch.md 6.3): the base clearance plus the fall
        /// one physics tick of game time could cover, capped at <see cref="MaxFloorMeters"/> so the
        /// camera stays near the ghost at any warp rate (owner ruling 2026-11-29). The cap cannot
        /// let stock kill the drone: <c>GhostCheckKillPatch</c> skips <c>Vessel.CheckKill</c> for
        /// it, and the mover writes it back above the floor every tick before the frame renders.
        /// </summary>
        internal static double TerrainFloorMeters(double verticalSpeed, double gameDtSeconds, double gravity)
        {
            if (double.IsNaN(verticalSpeed) || double.IsInfinity(verticalSpeed)) verticalSpeed = 0.0;
            if (double.IsNaN(gameDtSeconds) || double.IsInfinity(gameDtSeconds) || gameDtSeconds < 0.0) gameDtSeconds = 0.0;
            if (double.IsNaN(gravity) || double.IsInfinity(gravity) || gravity < 0.0) gravity = 0.0;
            double floor = CameraDroneFloorBaseMeters
                + Math.Max(0.0, -verticalSpeed * gameDtSeconds)
                + 0.5 * gravity * gameDtSeconds * gameDtSeconds;
            return Math.Min(floor, MaxFloorMeters);
        }

        internal static string FormatLimitLine(string source, string rule, float requested, float granted)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "warp limit source={0} rule={1} requested={2} granted={3}",
                source, rule, requested.ToString("0.##", ic), granted.ToString("0.##", ic));
        }

        private static double LookAheadAltitude(FarWatchWarpInputs i, double dt, double timeToPe, double peA)
        {
            if (dt > timeToPe)
                return peA;
            double r = FarWatchConicMath.RadiusAt(i.Conic, i.NowUT + dt);
            return double.IsNaN(r) ? -1.0 : r - i.BodyRadius;
        }

        private static double Limit(FarWatchWarpInputs i, int idx)
        {
            if (i.AltitudeLimits == null || i.AltitudeLimits.Length == 0)
                return 0.0;
            if (idx < 0) idx = 0;
            if (idx >= i.AltitudeLimits.Length) idx = i.AltitudeLimits.Length - 1;
            return i.AltitudeLimits[idx];
        }

        private static int MaxRateForAltitude(FarWatchWarpInputs i, double altitude)
        {
            int n = i.AltitudeLimits != null ? i.AltitudeLimits.Length : 0;
            for (int k = 0; k < n; k++)
            {
                if (i.AltitudeLimits[k] < altitude)
                    continue;
                return Math.Max(0, k - 1);
            }
            return i.WarpRates != null ? i.WarpRates.Length - 1 : 0;
        }
    }
}
