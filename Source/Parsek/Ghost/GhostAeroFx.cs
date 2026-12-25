using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The constants stock's <c>AerodynamicsFX</c> reads from <c>PhysicsGlobals</c> (Physics.cfg).
    /// <see cref="StockDefaults"/> are the shipped Physics.cfg values; the live renderer replaces
    /// them with the loaded <c>PhysicsGlobals</c> once per scene.
    /// </summary>
    internal struct AeroFxConstants
    {
        public float ThermalStartMach;
        public float ThermalFullMach;
        public double VelocityExponent;
        public double DensityScalar1;
        public double DensityExponent1;
        public double DensityScalar2;
        public double DensityExponent2;
        public double DensityFadeStart;
        public float MachFxFadeStart;
        public float MachFxFadeEnd;

        internal static AeroFxConstants StockDefaults => new AeroFxConstants
        {
            ThermalStartMach = 2.5f,
            ThermalFullMach = 3.75f,
            VelocityExponent = 3.5,
            DensityScalar1 = 0.0091,
            DensityExponent1 = 0.5,
            DensityScalar2 = 0.09,
            DensityExponent2 = 2.0,
            DensityFadeStart = 0.0015,
            MachFxFadeStart = 0.25f,
            MachFxFadeEnd = 0.0875f,
        };
    }

    /// <summary>A stock <c>MinMaxFloat</c>: <c>GetLerp(t) = Mathf.Lerp(min, max, t)</c>.</summary>
    internal struct AeroFxRange
    {
        public float Min;
        public float Max;

        internal AeroFxRange(float min, float max) { Min = min; Max = max; }

        internal float Lerp(float t) => Mathf.Lerp(Min, Max, t);
    }

    /// <summary>
    /// One stock <c>AeroFXState</c> (the prefab's <c>Condensation</c> or <c>ReentryHeat</c>): the
    /// look values the effect lerps by <c>FxScalar</c>.
    /// </summary>
    internal struct AeroFxLook
    {
        public Color ColorMin;
        public Color ColorMax;
        public AeroFxRange Length;
        public AeroFxRange EdgeFade;
        public AeroFxRange Falloff1;
        public AeroFxRange Falloff2;
        public AeroFxRange Falloff3;
        public AeroFxRange Intensity;
        public AeroFxRange Wobble;
        public AeroFxRange LightPower;
    }

    /// <summary>The blended values one frame of the effect draws with.</summary>
    internal struct AeroFxDrawValues
    {
        public Color Color;
        public float Length;
        public float EdgeFade;
        public float Falloff1;
        public float Falloff2;
        public float Falloff3;
        public float Intensity;
        public float Wobble;
        public float LightPower;
    }

    /// <summary>Why a ghost's own sheath is or is not drawn this frame.</summary>
    internal enum GhostAeroSheathDecision
    {
        Draw = 0,
        NoEffect = 1,
        MapView = 2,
        ThermalColorsDebug = 3,
        DetailOff = 4,
        OutOfReach = 6,
        NoStockAssets = 7,
        NoMeshes = 8,
        Isolated = 9,
        /// <summary>
        /// In reach and burning, but not one of the <see cref="GhostAeroFx.FullFireCap"/> nearest:
        /// the ghost wears the faint glow instead of the sheath.
        /// </summary>
        OverCap = 10,
    }

    /// <summary>
    /// Which of stock's two aero looks a ghost wears, read from stock's <c>FxScalar</c> and its
    /// thermal blend <c>state</c> (<c>AerodynamicsFX.LateUpdate</c> lerps every look value
    /// from the prefab's <c>Condensation</c> set to its <c>ReentryHeat</c> set by <c>state</c>).
    /// </summary>
    internal enum GhostAeroRegime
    {
        /// <summary>Scalar 0 or below: stock draws nothing.</summary>
        None = 0,
        /// <summary>State 0 (below Mach 2.5): only the white condensation set.</summary>
        Condensation = 1,
        /// <summary>State between 0 and 1 (Mach 2.5 to 3.75): both sets blended.</summary>
        Mixed = 2,
        /// <summary>State 1 (Mach 3.75 and up): only the reentry heat set.</summary>
        Flames = 3,
    }

    /// <summary>Why a ghost may or may not own the reentry light this frame.</summary>
    internal enum GhostAeroLightDecision
    {
        Offer = 0,
        NoEffect = 1,
        MapView = 2,
        OutOfReach = 4,
        NoStockLight = 5,
        NoMeshes = 6,
    }

    /// <summary>
    /// Diagnostic modes of the ghost reentry renderer, set only by the in-game FX rig through
    /// <c>GhostAeroFxRenderer.SetDiagnosticModeForTesting</c>; play always runs <see cref="Normal"/>.
    /// </summary>
    internal enum GhostAeroFxDiagnosticMode
    {
        Normal = 0,
        /// <summary>
        /// The sheath meshes are drawn on Parsek's FX camera with a plain bright unlit material and
        /// no replacement shader: shows whether that camera's output reaches the screen at all.
        /// </summary>
        SanityUnlit = 1,
        /// <summary>Parsek's scene depth pass is off: shows whether that pass hides the sheath.</summary>
        NoSceneDepth = 2,
    }

    /// <summary>
    /// A per-ghost rate-limit key, composed (<see cref="ParsekLog.ComposeKey"/>) only when the
    /// recording index differs from the one the cached key was built for.
    /// </summary>
    internal static class GhostAeroFxLogKeys
    {
        internal static string CachedLogKey(ref string key, ref int keyIdx, int recIdx,
            string subsystem, string prefix, string suffix)
        {
            if (key == null || keyIdx != recIdx)
            {
                key = ParsekLog.ComposeKey(subsystem,
                    prefix + recIdx.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix);
                keyIdx = recIdx;
            }
            return key;
        }
    }

    /// <summary>
    /// The conditions one ghost's reentry scalar was computed from on its last drive, kept so
    /// the shot frames of the parity rig can log them beside stock's own (the rig's real marks
    /// log stock's <c>FxScalar</c>, state, Mach and <c>airDensity</c>).
    /// </summary>
    internal struct AeroFxInputs
    {
        /// <summary>The speed the scalar used (m/s).</summary>
        public float Speed;
        /// <summary>The bracket's position chord speed (m/s): the bracket's mean, the fallback.</summary>
        public float ChordSpeed;
        /// <summary>True when <see cref="Speed"/> is the stock-read speed from the recorded speeds, false the chord's.</summary>
        public bool StockSpeed;
        public double Density;
        public double Temperature;
        /// <summary>Stock's sun and latitude temperature offset (K) folded into <see cref="Temperature"/>.</summary>
        public double TemperatureOffset;
        public float Mach;
        /// <summary>The unsmoothed scalar, clamped 0..1.</summary>
        public float RawFx;
        /// <summary>The scalar as stock keeps it, down to -0.2 in thin air: Firefly's strength starts below 0.</summary>
        public float RawScalar;
        public string Body;
    }

    /// <summary>
    /// Pure halves of the ghost reentry effect (part parity P9 Y1,
    /// docs/dev/design-part-ghost-parity.md G.7 "Y1 design"). Every rule here is stock's
    /// <c>AerodynamicsFX</c> / <c>FXCamera</c> arithmetic (KSP 1.12.5 decompile), applied to the
    /// ghost's own conditions instead of the active vessel's.
    /// </summary>
    internal static class GhostAeroFx
    {
        /// <summary><c>AerodynamicsFX.p0</c>: the heat flux at which <c>FxScalar</c> crosses 0.</summary>
        internal const double HeatFluxThreshold = 8000000.0;

        /// <summary><c>FXCamera.startFarClipPlane</c>'s field default (the prefab reads 300 too).</summary>
        internal const float StockFxReachMin = 300f;

        /// <summary><c>FXCamera.farClipPlaneBuffer</c>'s field default.</summary>
        internal const float StockFxReachBuffer = 100f;

        // --- The fire cap (owner ruling 2026-11-28 18:15, "Nearest 4, faint glow beyond";
        // todo GHOST-REENTRY-FIRE-PERF). Full fire is drawn only within GhostReach (the near ghost
        // range, owner words 2026-12-16; stock's own 300 m until then) and on at most FullFireCap
        // ghosts, the nearest to the camera; every other burning ghost wears one additive glow quad. ---

        /// <summary>
        /// The full fire's reach from the flight camera (m):
        /// <see cref="DistanceThresholds.GhostFlight.NearGhostRangeMeters"/>.
        /// </summary>
        internal const float FullFireReachMeters = (float)DistanceThresholds.GhostFlight.NearGhostRangeMeters;

        /// <summary>
        /// A ghost that drew the full sheath last frame keeps it until it is this share of the
        /// reach past it (or <see cref="ReachHysteresisMinMeters"/>, whichever is more), so a
        /// ghost hovering at the limit does not swap fire and glow every frame.
        /// </summary>
        internal const float ReachHysteresisFraction = 0.05f;

        /// <summary>The smallest slack (m) past the reach for a ghost that drew last frame.</summary>
        internal const float ReachHysteresisMinMeters = 10f;

        /// <summary>
        /// The farthest the velocity camera stands off a ghost (m), stock's base reach. The depth
        /// map covers twice the stand-off with a fixed pixel count, so a stand-off of 2.3 km would
        /// put a whole stage on a few texels and lose the ghost's self-occlusion; from here the
        /// flow is parallel already, and nearer ghosts keep stock's own box.
        /// </summary>
        internal const float VelocityCamMaxStandoff = StockFxReachMin;

        /// <summary>The most ghosts that draw the full sheath in one frame.</summary>
        internal const int FullFireCap = 4;

        /// <summary>
        /// A ghost that drew the full sheath last frame keeps its place unless a challenger is
        /// nearer by this share of the incumbent's distance (or <see cref="FullFireHysteresisMinMeters"/>,
        /// whichever is more), so two ghosts at about the same distance do not swap every frame.
        /// </summary>
        internal const float FullFireHysteresisFraction = 0.15f;

        /// <summary>The smallest lead (m) a challenger needs over an incumbent.</summary>
        internal const float FullFireHysteresisMinMeters = 5f;

        /// <summary>The glow's brightness at a full scalar, against the sheath's: faint.</summary>
        internal const float GlowBrightness = 0.35f;

        /// <summary>The glow quad's half size, in ghost bounds radii.</summary>
        internal const float GlowRadiusFactor = 1.6f;

        /// <summary>How far behind the ghost's centre, in bounds radii, the glow sits (the flame trails).</summary>
        internal const float GlowTrailFactor = 0.35f;

        /// <summary>The glow's layer: TransparentFX, which the flight cameras draw and stock's FX cameras do not.</summary>
        internal const int GlowLayer = 1;

        /// <summary><c>FXCamera.projectionRange</c>: the velocity camera's minimum far clip.</summary>
        internal const float StockVelocityCamRange = 50f;

        /// <summary>The velocity camera's starting orthographic size in <c>FXCamera.Start</c>.</summary>
        internal const float StockVelocityCamMinBox = 3f;

        /// <summary>
        /// <c>FXCamera.Start</c>'s occlusion map size when <c>GameSettings.AERO_FX_QUALITY</c> is
        /// outside 0..3 (its switch's default branch), and the size range the switch covers.
        /// </summary>
        internal const int StockOcclusionResolutionDefault = 512;
        internal const int StockOcclusionResolutionMin = 256;
        internal const int StockOcclusionResolutionMax = 2048;

        /// <summary>How long a pooled ghost depth map may sit unused before it is released.</summary>
        internal const float DepthMapIdleReleaseSeconds = 5f;

        /// <summary>
        /// The size of a ghost's own velocity depth map: stock's <c>FXCamera.occlusionMapResolution</c>
        /// (256 / 512 / 1024 / 2048 by <c>AERO_FX_QUALITY</c>), so a ghost's flame edges are as
        /// clean as the active vessel's. An unread or out-of-range value falls back to stock's
        /// default branch.
        /// </summary>
        internal static int OcclusionResolution(int stockResolution)
        {
            if (stockResolution < StockOcclusionResolutionMin || stockResolution > StockOcclusionResolutionMax)
                return StockOcclusionResolutionDefault;
            return stockResolution;
        }

        /// <summary>
        /// Whether the pooled depth map in the last slot can be released: it is past the slots
        /// this frame drew and has sat unused for <see cref="DepthMapIdleReleaseSeconds"/>.
        /// </summary>
        internal static bool ShouldReleasePooledDepthMap(int slot, int drawnThisFrame,
            float lastUsedTime, float now)
        {
            if (slot < drawnThisFrame) return false;
            if (float.IsNaN(lastUsedTime) || float.IsNaN(now)) return true;
            return now - lastUsedTime >= DepthMapIdleReleaseSeconds;
        }

        /// <summary>
        /// Whether a ghost is hidden from stock's FX camera and velocity camera this frame:
        /// only while stock's effect is on and the ghost is within its reach (stock paints nothing
        /// beyond its far clip, so masking a farther ghost would buy nothing).
        /// </summary>
        internal static bool ShouldMaskFromStockFx(bool stockFxCameraOn, bool withinReach)
            => stockFxCameraOn && withinReach;

        /// <summary>How far after stock's FX cameras the Parsek copies render (camera depth).</summary>
        internal const float CopyCameraDepthStep = 0.01f;

        /// <summary>
        /// The depth of the Parsek depth copy: just after both of stock's FX cameras (they sit at
        /// 2 or 3, <c>FXCamera.OnCameraChange</c>), so a frame renders stock's pass, then ours; the
        /// FX copy renders one step later still.
        /// </summary>
        internal static float CopyCameraDepth(float stockDepthCameraDepth, float stockFxCameraDepth)
        {
            if (float.IsNaN(stockDepthCameraDepth)) stockDepthCameraDepth = stockFxCameraDepth;
            if (float.IsNaN(stockFxCameraDepth)) stockFxCameraDepth = stockDepthCameraDepth;
            if (float.IsNaN(stockDepthCameraDepth)) return 3f + CopyCameraDepthStep;
            return Mathf.Max(stockDepthCameraDepth, stockFxCameraDepth) + CopyCameraDepthStep;
        }

        /// <summary>
        /// Whether a copy camera's depth must be written: only when it differs from the wanted
        /// value (a NaN on either side counts as different). Unity orders cameras by depth, so a
        /// depth write can re-order the camera; the renderer writes it only on a change, never
        /// every frame.
        /// </summary>
        internal static bool CameraDepthNeedsWrite(float current, float wanted) => !(current == wanted);

        /// <summary>The inputs as one grep-stable, culture-invariant log fragment.</summary>
        internal static string FormatInputs(in AeroFxInputs i)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "speed={0:F1} speedSource={1} chordSpeed={2:F1} rho={3:F5} temp={4:F1}K tempOffset={5:F1}K mach={6:F3} rawFx={7:F3}",
                i.Speed, i.StockSpeed ? "stock" : "chord", i.ChordSpeed, i.Density, i.Temperature,
                i.TemperatureOffset, i.Mach, i.RawFx);
        }

        /// <summary>
        /// Whether a renderer on this layer is one stock's FX or velocity camera could draw.
        /// </summary>
        internal static bool LayerSeenByStockFx(int layer, int stockFxMask, int stockVelocityMask)
        {
            if (layer < 0 || layer > 31) return false;
            return ((stockFxMask | stockVelocityMask) & (1 << layer)) != 0;
        }

        /// <summary>
        /// Draw calls one ghost mesh costs the sheath per drawn frame: one per submesh that has a
        /// material (the renderer draws the same pairs).
        /// </summary>
        internal static int SubmeshDraws(int subMeshCount, int materialCount)
            => System.Math.Max(0, System.Math.Min(subMeshCount, materialCount));

        /// <summary>
        /// The one line a reentry FX build logs: what this ghost costs while its sheath draws, and
        /// the shared per-frame part (one scene depth pass and one light while any ghost draws).
        /// </summary>
        internal static string FormatBuildCost(int ghostIndex, string vesselName, int glowMaterials,
            int sheathMeshes, int sheathDrawCalls)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Reentry FX built for ghost #{0} \"{1}\": particles=0 glowMaterials={2} sheathMeshes={3}; " +
                "per frame while its sheath draws: drawCalls={4} velocityDepthRenders=1 " +
                "(its own depth map at stock's occlusion size); shared per frame while any ghost draws: " +
                "sceneDepthPass=1 light=1, no ghost cap; while stock's fire is on: its renderers are " +
                "hidden from stock's FX and velocity cameras",
                ghostIndex, vesselName ?? "?", glowMaterials, sheathMeshes, sheathDrawCalls);
        }

        /// <summary>
        /// Stock's <c>AerodynamicsFX.Update</c> + <c>LateUpdate</c> scalar for one set of
        /// conditions. Returns <c>FxScalar</c> (can be negative: stock draws only above 0) and
        /// the thermal blend <paramref name="state"/> (0 = condensation, 1 = reentry heat).
        /// </summary>
        internal static float ComputeFxScalar(double density, double speed, float mach,
            in AeroFxConstants c, out float state)
        {
            state = 0f;
            if (double.IsNaN(density) || double.IsNaN(speed) || float.IsNaN(mach)
                || density <= 0.0 || speed < 0.0)
                return 0f;

            // Update: density fade toward the top of the atmosphere, then the density curve.
            double densityFactor = density;
            if (densityFactor < c.DensityFadeStart && c.DensityFadeStart > 0.0)
            {
                // UtilMath.Lerp(0, rho, rho * multiplier), which clamps its t to 0..1: the
                // multiplier is rounded up, so just below the fade start t is a little over 1.
                double cutoffMultiplier = System.Math.Ceiling(1.0 / c.DensityFadeStart);
                double t = densityFactor * cutoffMultiplier;
                if (t > 1.0) t = 1.0;
                densityFactor = densityFactor * t;
            }
            densityFactor = System.Math.Pow(densityFactor, c.DensityExponent1) * c.DensityScalar1
                + System.Math.Pow(densityFactor, c.DensityExponent2) * c.DensityScalar2;
            state = Mathf.InverseLerp(c.ThermalStartMach, c.ThermalFullMach, mach);

            // LateUpdate.
            if (!(densityFactor * speed > 0.0))
                return 0f;
            double heatFlux = 0.5 * densityFactor * System.Math.Pow(speed, c.VelocityExponent);
            float fx = (float)System.Math.Min(1.0,
                (heatFlux - HeatFluxThreshold) / (5.0 * HeatFluxThreshold));
            state = Mathf.Clamp01(state);
            if (state < 1f && (float)density < c.MachFxFadeStart)
            {
                float fade = 0f;
                if ((float)density > c.MachFxFadeEnd)
                    fade = (c.MachFxFadeEnd - (float)density) / (c.MachFxFadeEnd - c.MachFxFadeStart);
                fx *= Mathf.Lerp(fade, 1f, state);
            }
            return fx;
        }

        /// <summary>
        /// The heat share of the effect, which drives the ghost's glow and char layers: stock's
        /// scalar times its thermal blend, so the condensation of a fast pass in dense air does not
        /// heat the hull (dark below Mach 2.5, as the glow was before).
        /// </summary>
        internal static float ThermalShare(float fxScalar, float state)
            => Mathf.Clamp01(fxScalar) * Mathf.Clamp01(state);

        /// <summary>
        /// The condensation share of the effect: stock's scalar times the weight its blend gives
        /// the <c>Condensation</c> set (1 - state). Below Mach 2.5 it is the whole scalar; it
        /// reaches 0 at Mach 3.75. In air thinner than <c>aeroFXMachFXFadeEnd</c> (0.0875) the
        /// scalar itself is already 0 below Mach 2.5, so the white look shows only in dense air.
        /// </summary>
        internal static float CondensationShare(float fxScalar, float state)
            => Mathf.Clamp01(fxScalar) * (1f - Mathf.Clamp01(state));

        /// <summary>
        /// Which look stock would draw for this scalar and blend: none at a scalar of 0 or below,
        /// condensation at state 0, flames at state 1, mixed between. A NaN scalar is none, a
        /// NaN state is read as 0 (stock's <c>Mathf.InverseLerp</c> never returns NaN for a
        /// finite Mach).
        /// </summary>
        internal static GhostAeroRegime ClassifyRegime(float fxScalar, float state)
        {
            if (!(fxScalar > 0f)) return GhostAeroRegime.None;
            if (!(state > 0f)) return GhostAeroRegime.Condensation;
            if (state >= 1f) return GhostAeroRegime.Flames;
            return GhostAeroRegime.Mixed;
        }

        /// <summary>The shortest gap between two aero regime lines of one ghost (seconds).</summary>
        internal const double RegimeLogIntervalSeconds = 1.0;

        /// <summary>
        /// Logs a ghost's aero regime when it differs from the one last logged for that ghost
        /// (<see cref="ReentryFxInfo.lastLoggedAeroRegime"/>), at most once per
        /// <see cref="RegimeLogIntervalSeconds"/> per ghost; a change inside the interval is
        /// counted and logged with the next line, so the log always catches up with the current
        /// regime. Called every drive: a stable regime costs two compares and builds nothing.
        /// Returns true when a line was written.
        /// </summary>
        internal static bool NoteRegime(ReentryFxInfo info, int recIdx, float fxScalar)
        {
            if (info == null) return false;
            GhostAeroRegime regime = ClassifyRegime(fxScalar, info.aeroState);
            if (regime != info.lastSeenAeroRegime)
            {
                info.lastSeenAeroRegime = regime;
                info.aeroRegimeChangesUnlogged++;
            }
            if (regime == info.lastLoggedAeroRegime || !ParsekLog.IsVerboseEnabled) return false;
            string key = GhostAeroFxLogKeys.CachedLogKey(ref info.regimeLogKey, ref info.regimeLogKeyIdx,
                recIdx, "ReentryFx", "aero-regime-", "");
            if (!ParsekLog.TryClaimRateLimitSlot(key, RegimeLogIntervalSeconds, out int _)) return false;
            GhostAeroRegime was = info.lastLoggedAeroRegime;
            int changes = info.aeroRegimeChangesUnlogged;
            info.lastLoggedAeroRegime = regime;
            info.aeroRegimeChangesUnlogged = 0;
            ParsekLog.Verbose("ReentryFx", FormatRegimeChange(recIdx, regime, was, changes, fxScalar,
                info.aeroState, info.lastInputs));
            return true;
        }

        /// <summary>One ghost's aero regime line, culture-invariant.</summary>
        internal static string FormatRegimeChange(int recIdx, GhostAeroRegime regime, GhostAeroRegime was,
            int changes, float fxScalar, float state, in AeroFxInputs inputs)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Ghost #{0} aero regime: {1} (was {2}, changes={3}) fx={4:F3} state={5:F2} white={6:F3} heat={7:F3} {8}",
                recIdx, regime, was, changes, fxScalar, state, CondensationShare(fxScalar, state),
                ThermalShare(fxScalar, state), FormatInputs(inputs));
        }

        /// <summary>
        /// One of stock's two prefab look sets as a log fragment (each value min..max, the colour
        /// min -> max), so a flight log records the condensation and heat looks the ghosts draw.
        /// </summary>
        internal static string FormatLook(string name, in AeroFxLook l)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(ic,
                "{0} color=({1:F2},{2:F2},{3:F2},{4:F2})->({5:F2},{6:F2},{7:F2},{8:F2}) length={9} edgeFade={10} " +
                "falloff={11}/{12}/{13} intensity={14} wobble={15} lightPower={16}",
                name ?? "?", l.ColorMin.r, l.ColorMin.g, l.ColorMin.b, l.ColorMin.a,
                l.ColorMax.r, l.ColorMax.g, l.ColorMax.b, l.ColorMax.a,
                FormatRange(l.Length), FormatRange(l.EdgeFade), FormatRange(l.Falloff1),
                FormatRange(l.Falloff2), FormatRange(l.Falloff3), FormatRange(l.Intensity),
                FormatRange(l.Wobble), FormatRange(l.LightPower));
        }

        private static string FormatRange(AeroFxRange r)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:G4}..{1:G4}", r.Min, r.Max);

        /// <summary>
        /// <c>AerodynamicsFX.LateUpdate</c>'s blend: every look value is
        /// <c>Lerp(Condensation.x.GetLerp(FxScalar), ReentryHeat.x.GetLerp(FxScalar), state)</c>.
        /// The light power is floored at 0 (Unity clamps a negative light intensity the same way).
        /// </summary>
        internal static AeroFxDrawValues Blend(in AeroFxLook condensation, in AeroFxLook heat,
            float fxScalar, float state)
        {
            Color c0 = Color.Lerp(condensation.ColorMin, condensation.ColorMax, fxScalar);
            Color c1 = Color.Lerp(heat.ColorMin, heat.ColorMax, fxScalar);
            Color color = Color.Lerp(c0, c1, state);
            color.a = 1f;
            return new AeroFxDrawValues
            {
                Color = color,
                Length = Mix(condensation.Length, heat.Length, fxScalar, state),
                EdgeFade = Mix(condensation.EdgeFade, heat.EdgeFade, fxScalar, state),
                Falloff1 = Mix(condensation.Falloff1, heat.Falloff1, fxScalar, state),
                Falloff2 = Mix(condensation.Falloff2, heat.Falloff2, fxScalar, state),
                Falloff3 = Mix(condensation.Falloff3, heat.Falloff3, fxScalar, state),
                Intensity = Mix(condensation.Intensity, heat.Intensity, fxScalar, state),
                Wobble = Mix(condensation.Wobble, heat.Wobble, fxScalar, state),
                LightPower = Mathf.Max(0f, Mix(condensation.LightPower, heat.LightPower, fxScalar, state)),
            };
        }

        private static float Mix(AeroFxRange a, AeroFxRange b, float fxScalar, float state)
            => Mathf.Lerp(a.Lerp(fxScalar), b.Lerp(fxScalar), state);

        /// <summary>
        /// The detail level a ghost sheath draws at while a mod that replaces stock's aero FX has
        /// zeroed stock's: <c>GameSettings.AERO_FX_QUALITY</c>'s stock default (3).
        /// </summary>
        internal const int StockReplacedGhostDetailLevel = 3;

        /// <summary>
        /// Loaded assembly names of mods that switch stock's reentry flames off to draw their
        /// own on real vessels only (Firefly sets <c>AERO_FX_QUALITY</c> to 0 at startup). A
        /// ghost is not a vessel, so such a mod draws nothing on it.
        /// </summary>
        internal static readonly string[] StockAeroFxReplacementAssemblies = { "Firefly" };

        /// <summary>
        /// The replacement mod a loaded assembly is, or null. Matched on the assembly name or
        /// the dll file name without its extension, ignoring case; a companion assembly
        /// (FireflyAPI, FireflyInstallChecker) is not the mod itself.
        /// </summary>
        internal static string MatchStockAeroFxReplacement(string assemblyName, string dllName)
        {
            for (int i = 0; i < StockAeroFxReplacementAssemblies.Length; i++)
            {
                string known = StockAeroFxReplacementAssemblies[i];
                if (string.Equals(assemblyName, known, StringComparison.OrdinalIgnoreCase))
                    return known;
                string dll = dllName;
                if (!string.IsNullOrEmpty(dll) && dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    dll = dll.Substring(0, dll.Length - 4);
                if (string.Equals(dll, known, StringComparison.OrdinalIgnoreCase))
                    return known;
            }
            return null;
        }

        /// <summary>
        /// The detail level the ghost sheath draws at: stock's own, except that while a mod
        /// that replaces stock's aero FX has zeroed it, ghosts draw at
        /// <see cref="StockReplacedGhostDetailLevel"/> (that mod cannot draw on a ghost). A
        /// player who set aero FX off with no such mod sees no ghost fire, as stock.
        /// </summary>
        internal static int GhostDetailLevel(int stockDetailLevel, bool stockFxReplacedByMod)
        {
            if (stockDetailLevel > 0 || !stockFxReplacedByMod) return stockDetailLevel;
            return StockReplacedGhostDetailLevel;
        }

        /// <summary>
        /// <c>FXCamera.Start</c>'s occlusion map size for an <c>AERO_FX_QUALITY</c> (its switch:
        /// 0 -> 256, 2 -> 1024, 3 -> 2048, anything else 512).
        /// </summary>
        internal static int StockOcclusionResolutionForQuality(int quality)
        {
            switch (quality)
            {
                case 0: return StockOcclusionResolutionMin;
                case 2: return 1024;
                case 3: return StockOcclusionResolutionMax;
                default: return StockOcclusionResolutionDefault;
            }
        }

        /// <summary>
        /// The ghost depth map size: stock's own occlusion size, or, when the ghost detail level
        /// was raised over stock's zero, the size stock would use at that level.
        /// </summary>
        internal static int GhostOcclusionResolution(int stockResolution, int stockDetailLevel,
            int ghostDetailLevel)
        {
            if (ghostDetailLevel != stockDetailLevel)
                return StockOcclusionResolutionForQuality(ghostDetailLevel);
            return OcclusionResolution(stockResolution);
        }

        /// <summary>
        /// <c>AerodynamicsFX</c> picks <c>min(count - detailLevel, count - 1)</c> and
        /// <c>FXCamera.OnPreRender</c> clamps it into the array.
        /// </summary>
        internal static int ShaderLod(int shaderCount, int detailLevel)
        {
            if (shaderCount <= 0) return -1;
            int lod = System.Math.Min(shaderCount - detailLevel, shaderCount - 1);
            return Mathf.Clamp(lod, 0, shaderCount - 1);
        }

        /// <summary><c>_FXColor</c>'s alpha in <c>FXCamera.OnPreRender</c>.</summary>
        internal static float FxColorAlpha(float intensity, int shaderLod)
            => intensity * (shaderLod + 1);

        /// <summary>
        /// How far from the flight camera stock's FX camera draws: its far clip,
        /// <c>max(startFarClipPlane, FlightCamera.Distance + farClipPlaneBuffer)</c>.
        /// </summary>
        internal static float StockReach(float flightCameraDistance)
        {
            if (float.IsNaN(flightCameraDistance) || flightCameraDistance < 0f)
                flightCameraDistance = 0f;
            return Mathf.Max(StockFxReachMin, flightCameraDistance + StockFxReachBuffer);
        }

        /// <summary>
        /// How far from the flight camera a ghost draws the full fire: the near ghost range, or
        /// stock's own reach where the player's zoom pushes that farther out.
        /// </summary>
        internal static float GhostReach(float stockReach, float fullFireReach)
        {
            if (float.IsNaN(fullFireReach)) return stockReach;
            return Mathf.Max(stockReach, fullFireReach);
        }

        /// <summary>
        /// The reach for one ghost this frame: <paramref name="reach"/>, with the hysteresis slack
        /// when it drew the full sheath last frame.
        /// </summary>
        internal static float ReachFor(float reach, bool drewLastFrame)
            => drewLastFrame
                ? reach + Mathf.Max(ReachHysteresisMinMeters, reach * ReachHysteresisFraction)
                : reach;

        /// <summary>
        /// The far clip of Parsek's two FX camera copies: stock's reach, or as far as the farthest
        /// ghost drawn this frame needs (its far side plus stock's buffer for the flame behind
        /// it). The depth copy draws the scene out to this clip, so a frame with no far fire
        /// costs what it did before the reach grew.
        /// </summary>
        internal static float CopyFarClip(float stockReach, float farthestDrawn)
        {
            if (float.IsNaN(farthestDrawn) || float.IsInfinity(farthestDrawn)) return stockReach;
            return Mathf.Max(stockReach, farthestDrawn + StockFxReachBuffer);
        }

        /// <summary>
        /// The camera distance a ghost's velocity camera stands off by: its own, at most
        /// <see cref="VelocityCamMaxStandoff"/>. An unknown distance passes through
        /// (<see cref="VelocityCamBox"/> has its fallback).
        /// </summary>
        internal static float VelocityCamStandoff(float cameraDistance)
            => cameraDistance > VelocityCamMaxStandoff && !float.IsInfinity(cameraDistance)
                ? VelocityCamMaxStandoff : cameraDistance;

        /// <summary>Whether a ghost of this radius at this distance from the camera is within reach.</summary>
        internal static bool WithinReach(float cameraDistance, float boundsRadius, float reach)
        {
            if (float.IsNaN(cameraDistance) || float.IsInfinity(cameraDistance)) return false;
            return cameraDistance - Mathf.Max(0f, boundsRadius) <= reach;
        }

        /// <summary>
        /// The velocity camera's box (orthographic half size, which is also how far ahead of the
        /// ghost along its flow the camera stands) and far clip, as <c>FXCamera.LateUpdate</c>
        /// sets them for the active vessel: <c>cameraDistance = max(FlightCamera.Distance,
        /// |vesselSize|)</c>, the camera at <c>pivot - effectDirection * cameraDistance</c>,
        /// <c>orthographicSize = cameraDistance</c>, <c>farClipPlane = max(projectionRange,
        /// cameraDistance + |vesselSize|)</c>. For a ghost the camera distance is the main
        /// camera's distance to the ghost. The stand-off matters to the look: a 3 m box (the
        /// ghost's own size, flight 3 of 2026-11-28) fanned the flame out from a point just ahead
        /// of the ghost where stock's streams back in parallel. An unknown distance falls back to
        /// <c>FXCamera.Start</c>'s 3 m.
        /// </summary>
        internal static void VelocityCamBox(float ghostSize, float cameraDistance, out float box, out float far)
        {
            if (float.IsNaN(ghostSize) || float.IsInfinity(ghostSize) || ghostSize < 0f) ghostSize = 0f;
            if (float.IsNaN(cameraDistance) || float.IsInfinity(cameraDistance) || cameraDistance < 0f)
                cameraDistance = StockVelocityCamMinBox;
            box = Mathf.Max(cameraDistance, ghostSize);
            far = Mathf.Max(StockVelocityCamRange, box + ghostSize);
        }

        /// <summary>
        /// Whether a ghost may draw its own sheath this frame (owner ruling 2026-11-28 01:06: every
        /// ghost wears its own fire, with its own direction and strength, even while stock's fire
        /// is on). Stock's gates come first (scalar above 0, map closed, thermal-colour debug off,
        /// detail level above 0), then the fire's reach (<see cref="GhostReach"/>), visible meshes
        /// and the isolation test mode. A <see cref="GhostAeroSheathDecision.Draw"/> is a
        /// candidate: the renderer then keeps the <see cref="FullFireCap"/> nearest
        /// (<see cref="SelectNearest"/>) and turns the rest into
        /// <see cref="GhostAeroSheathDecision.OverCap"/>.
        /// </summary>
        internal static GhostAeroSheathDecision DecideSheath(float fxScalar, bool mapView,
            bool thermalColorsDebug, int detailLevel, bool assetsReady, bool withinReach,
            int meshCount, bool isolated)
        {
            if (!(fxScalar > 0f)) return GhostAeroSheathDecision.NoEffect;
            if (mapView) return GhostAeroSheathDecision.MapView;
            if (thermalColorsDebug) return GhostAeroSheathDecision.ThermalColorsDebug;
            if (detailLevel <= 0) return GhostAeroSheathDecision.DetailOff;
            if (!assetsReady) return GhostAeroSheathDecision.NoStockAssets;
            if (!withinReach) return GhostAeroSheathDecision.OutOfReach;
            if (meshCount <= 0) return GhostAeroSheathDecision.NoMeshes;
            if (isolated) return GhostAeroSheathDecision.Isolated;
            return GhostAeroSheathDecision.Draw;
        }

        /// <summary>
        /// Whether a ghost may own the reentry light this frame. Stock lights at any detail level
        /// while its scalar is above 0 and the map is closed; the ghost light also needs the fire's
        /// reach and a visible mesh (a hidden ghost, a loop pause, lights nothing). Stock's own
        /// light being on does not stop it: the ghost's fire is its own.
        /// </summary>
        internal static GhostAeroLightDecision DecideLight(float fxScalar, bool mapView,
            bool stockLightAvailable, bool withinReach, int visibleMeshCount)
        {
            if (!(fxScalar > 0f)) return GhostAeroLightDecision.NoEffect;
            if (mapView) return GhostAeroLightDecision.MapView;
            if (!stockLightAvailable) return GhostAeroLightDecision.NoStockLight;
            if (!withinReach) return GhostAeroLightDecision.OutOfReach;
            if (visibleMeshCount <= 0) return GhostAeroLightDecision.NoMeshes;
            return GhostAeroLightDecision.Offer;
        }

        /// <summary>
        /// The distance a full-fire candidate is ranked by: its camera distance, less the
        /// hysteresis lead when it drew the full sheath last frame. An unknown distance ranks last.
        /// </summary>
        internal static float FullFireRankDistance(float cameraDistance, bool drewLastFrame)
        {
            if (float.IsNaN(cameraDistance) || float.IsInfinity(cameraDistance)) return float.MaxValue;
            if (cameraDistance < 0f) cameraDistance = 0f;
            if (!drewLastFrame) return cameraDistance;
            return cameraDistance - Mathf.Max(FullFireHysteresisMinMeters,
                cameraDistance * FullFireHysteresisFraction);
        }

        /// <summary>
        /// Picks the <paramref name="cap"/> smallest of the first <paramref name="count"/> rank
        /// distances into <paramref name="chosen"/> (indices, nearest first; a tie keeps the lower
        /// index) and returns how many it picked. One insertion pass over a buffer of the cap's
        /// size: no sort of every candidate and no allocation.
        /// </summary>
        internal static int SelectNearest(float[] rank, int count, int cap, int[] chosen)
        {
            if (rank == null || chosen == null) return 0;
            if (count > rank.Length) count = rank.Length;
            if (cap > chosen.Length) cap = chosen.Length;
            if (count <= 0 || cap <= 0) return 0;
            int picked = 0;
            for (int i = 0; i < count; i++)
            {
                float r = rank[i];
                if (picked == cap && !(r < rank[chosen[picked - 1]])) continue;
                int at = picked < cap ? picked++ : cap - 1;
                while (at > 0 && r < rank[chosen[at - 1]])
                {
                    chosen[at] = chosen[at - 1];
                    at--;
                }
                chosen[at] = i;
            }
            return picked;
        }

        /// <summary>
        /// Whether a burning ghost that draws no sheath wears the faint glow: only one stock's
        /// gates passed that lost on distance (<see cref="GhostAeroSheathDecision.OutOfReach"/>)
        /// or on the cap (<see cref="GhostAeroSheathDecision.OverCap"/>), with a visible mesh and
        /// no isolation frame (which hides the fire, glow included).
        /// </summary>
        internal static bool DecideGlow(GhostAeroSheathDecision decision, int visibleMeshCount, bool isolated)
            => (decision == GhostAeroSheathDecision.OutOfReach || decision == GhostAeroSheathDecision.OverCap)
                && visibleMeshCount > 0 && !isolated;

        /// <summary>
        /// The glow's additive tint: the sheath's blended colour, premultiplied by the scalar and
        /// <see cref="GlowBrightness"/> (an additive pass reads black as nothing).
        /// </summary>
        internal static Color GlowTint(Color fireColor, float fxScalar)
        {
            float k = Mathf.Clamp01(fxScalar) * GlowBrightness;
            return new Color(Mathf.Clamp01(fireColor.r) * k, Mathf.Clamp01(fireColor.g) * k,
                Mathf.Clamp01(fireColor.b) * k, k);
        }

        /// <summary>The glow quad's half size (m) for a ghost of this bounds radius (at least 1 m).</summary>
        internal static float GlowHalfSize(float boundsRadius)
        {
            if (float.IsNaN(boundsRadius) || float.IsInfinity(boundsRadius) || boundsRadius < 1f)
                boundsRadius = 1f;
            return boundsRadius * GlowRadiusFactor;
        }

        /// <summary>The nearer offer wins the one light; ties keep the first.</summary>
        internal static bool LightOfferWins(bool haveCurrent, float currentDistance, float offerDistance)
            => !haveCurrent || offerDistance < currentDistance;

        /// <summary>
        /// Whether a ghost mesh is one stock's FX camera would draw: its renderer on, its object
        /// active and its layer one that camera sees (stock's camera draws layers 0 and 17, so a
        /// part model on another layer, a plume or a transparent helper, wears no fire on stock's
        /// vessel either).
        /// </summary>
        internal static bool SheathMeshVisible(bool rendererEnabled, bool activeInHierarchy, int layer,
            int stockFxMask)
            => rendererEnabled && activeInHierarchy && LayerSeenByStockFx(layer, stockFxMask, 0);

        /// <summary>Frames a diagnostic capture waits for a drawing frame before it gives up.</summary>
        internal const int DiagnosticCaptureTimeoutFrames = 300;

        /// <summary>Whether a capture requested at <paramref name="requestFrame"/> is abandoned.</summary>
        internal static bool ShouldAbandonCapture(int requestFrame, int frame)
            => frame - requestFrame > DiagnosticCaptureTimeoutFrames;

        /// <summary>Whether Parsek's scene depth pass runs in this diagnostic mode.</summary>
        internal static bool SceneDepthPassOn(GhostAeroFxDiagnosticMode mode)
            => mode != GhostAeroFxDiagnosticMode.NoSceneDepth;

        /// <summary>Whether the FX camera draws through stock's replacement shader in this mode.</summary>
        internal static bool UsesReplacementShader(GhostAeroFxDiagnosticMode mode)
            => mode != GhostAeroFxDiagnosticMode.SanityUnlit;

        /// <summary>
        /// A one-line summary of a captured colour image: how many pixels differ from the clear
        /// colour, the brightest channel values among them and their mean alpha.
        /// </summary>
        internal static string DescribePixels(Color32[] pixels, Color32 background)
        {
            if (pixels == null || pixels.Length == 0) return "pixels=0";
            int covered = 0;
            byte maxR = 0, maxG = 0, maxB = 0;
            long alphaSum = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                if (p.r == background.r && p.g == background.g && p.b == background.b && p.a == background.a)
                    continue;
                covered++;
                if (p.r > maxR) maxR = p.r;
                if (p.g > maxG) maxG = p.g;
                if (p.b > maxB) maxB = p.b;
                alphaSum += p.a;
            }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "pixels={0} covered={1} ({2:F3}%) maxRGB=({3},{4},{5}) meanAlphaCovered={6:F1}",
                pixels.Length, covered, 100.0 * covered / pixels.Length, maxR, maxG, maxB,
                covered > 0 ? (double)alphaSum / covered : 0.0);
        }

        /// <summary>
        /// A one-line summary of a depth map read back as colour (depth in the red channel): its
        /// red range and how many pixels differ from the corner pixel (the cleared far value).
        /// </summary>
        internal static string DescribeDepthPixels(Color32[] pixels)
        {
            if (pixels == null || pixels.Length == 0) return "pixels=0";
            byte min = 255, max = 0;
            byte corner = pixels[0].r;
            int differ = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                byte r = pixels[i].r;
                if (r < min) min = r;
                if (r > max) max = r;
                if (r != corner) differ++;
            }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "pixels={0} red={1}..{2} corner={3} differFromCorner={4} ({5:F3}%)",
                pixels.Length, min, max, corner, differ, 100.0 * differ / pixels.Length);
        }

        /// <summary>
        /// How many pixels differ from <paramref name="background"/> and the sum of their RGB
        /// (a coverage-weighted brightness, to compare one mesh's share of a capture).
        /// </summary>
        internal static void MeasurePixels(Color32[] pixels, Color32 background, out int covered, out long rgbSum)
        {
            covered = 0;
            rgbSum = 0;
            if (pixels == null) return;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                if (p.r == background.r && p.g == background.g && p.b == background.b && p.a == background.a)
                    continue;
                covered++;
                rgbSum += p.r + p.g + p.b;
            }
        }

        /// <summary>
        /// Pixels whose R, G or B differ by more than <paramref name="threshold"/> between two
        /// captures of one size; -1 when the sizes differ.
        /// </summary>
        internal static int CountDifferingPixels(Color32[] a, Color32[] b, int threshold)
        {
            if (a == null || b == null || a.Length != b.Length) return -1;
            int differ = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (System.Math.Abs(a[i].r - b[i].r) > threshold
                    || System.Math.Abs(a[i].g - b[i].g) > threshold
                    || System.Math.Abs(a[i].b - b[i].b) > threshold)
                    differ++;
            }
            return differ;
        }

        /// <summary>
        /// The texel of a square velocity depth map of <paramref name="size"/> pixels that a
        /// point in the velocity camera's space (x right, y up, orthographic half size
        /// <paramref name="box"/>) falls on, row 0 at the bottom as a read-back has it; false
        /// outside the map.
        /// </summary>
        internal static bool TryVelocityMapTexel(float camX, float camY, float box, int size, out int px, out int py)
        {
            px = -1;
            py = -1;
            if (!(box > 0f) || size <= 0 || float.IsNaN(camX) || float.IsNaN(camY)) return false;
            float u = camX / box * 0.5f + 0.5f;
            float v = camY / box * 0.5f + 0.5f;
            if (u < 0f || u >= 1f || v < 0f || v >= 1f) return false;
            px = Mathf.Clamp((int)(u * size), 0, size - 1);
            py = Mathf.Clamp((int)(v * size), 0, size - 1);
            return true;
        }

        /// <summary>
        /// The distance ahead of the velocity camera (orthographic, near 0) that an 8-bit
        /// read-back of its depth map stands for: depth runs linearly from the camera to the far
        /// clip, stored as 1 - d / far on a reversed-Z device and d / far otherwise.
        /// </summary>
        internal static float VelocityMapDistance(byte value, float far, bool reversedZ)
        {
            float d = value / 255f;
            return (reversedZ ? 1f - d : d) * far;
        }

        /// <summary>
        /// One sheath mesh's line in a rig capture: what it is, what it alone draws through the
        /// FX shader (pixels covered, summed RGB), and where its bounds stand against the ghost's
        /// own velocity depth map at its centre texel (distances from the velocity camera; a
        /// positive behindMap means its nearest bound lies behind the surface the map holds there,
        /// in the shadow stock's occlusion test hides).
        /// </summary>
        internal static string FormatSheathMeshProbe(int index, string objectName, string meshName,
            string material, int layer, int vertices, int fxCovered, long fxRgbSum,
            float centerDistance, float nearDistance, bool onMap, int texelX, int texelY,
            byte mapValue, float mapDistance)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string map = onMap
                ? string.Format(ic, "mapD={0:F2}m texel=({1},{2}) raw={3} behindMap={4:F2}m",
                    mapDistance, texelX, texelY, mapValue, nearDistance - mapDistance)
                : "mapD=off-map";
            return string.Format(ic,
                "mesh[{0}] '{1}'/'{2}' {3} L{4} verts={5} fxPx={6} fxSum={7} d={8:F2}m dNear={9:F2}m {10}",
                index, objectName ?? "?", meshName ?? "?", material ?? "?", layer, vertices, fxCovered,
                fxRgbSum, centerDistance, nearDistance, map);
        }

        /// <summary>One camera's state for the renderer's camera dump.</summary>
        internal static string FormatCameraState(string name, bool enabled, bool activeInHierarchy,
            float depth, string clearFlags, int cullingMask, string target, float near, float far,
            float fov, bool orthographic, string depthTextureMode)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "'{0}' enabled={1} active={2} depth={3:G6} clear={4} mask=0x{5:X} target={6} near={7:G4} " +
                "far={8:G6} fov={9:F1} ortho={10} depthTex={11}",
                name ?? "?", enabled, activeInHierarchy, depth, clearFlags ?? "?", cullingMask,
                target ?? "screen", near, far, fov, orthographic, depthTextureMode ?? "?");
        }
    }

    /// <summary>
    /// Keeps ghost renderers out of stock's FX and velocity cameras without touching what any
    /// other camera sees (G.7 "Y1 design", masking). Before one of stock's two cameras culls,
    /// <see cref="PreCull"/> sets <c>Renderer.forceRenderingOff</c> on each candidate that is not
    /// already off and remembers exactly those; every other camera's cull, every post-render, the
    /// renderer's next LateUpdate and its disable / destroy restore them. A renderer something else
    /// switched off is never touched, and a mask can never outlive the stock camera's render: the
    /// main camera's next cull restores it first even if stock's post-render never came. Pure over
    /// the two delegates, so the ledger is unit-tested with plain objects.
    /// </summary>
    internal sealed class StockFxMaskLedger<T> where T : class
    {
        private readonly System.Func<T, bool> isOff;
        private readonly System.Action<T, bool> setOff;
        private readonly System.Collections.Generic.List<T> candidates = new System.Collections.Generic.List<T>();
        private readonly System.Collections.Generic.List<T> masked = new System.Collections.Generic.List<T>();

        internal StockFxMaskLedger(System.Func<T, bool> isOff, System.Action<T, bool> setOff)
        {
            this.isOff = isOff ?? throw new System.ArgumentNullException(nameof(isOff));
            this.setOff = setOff ?? throw new System.ArgumentNullException(nameof(setOff));
        }

        internal int CandidateCount => candidates.Count;
        internal int MaskedCount => masked.Count;

        /// <summary>Renderers masked by the last stock-camera cull (for the frame line).</summary>
        internal int LastMaskedCount { get; private set; }

        /// <summary>Writes that failed (a destroyed renderer), summed since the last read.</summary>
        internal int FailedWrites { get; private set; }

        internal void ClearCandidates() => candidates.Clear();

        internal void AddCandidate(T item)
        {
            if (item != null) candidates.Add(item);
        }

        internal int TakeFailedWrites()
        {
            int n = FailedWrites;
            FailedWrites = 0;
            return n;
        }

        /// <summary>
        /// A camera is about to cull. Stock's FX or velocity camera masks the candidates; any
        /// other camera restores whatever is still masked. Returns how many are masked after.
        /// </summary>
        internal int PreCull(bool stockFxCamera)
        {
            Restore();
            if (!stockFxCamera) return 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                T item = candidates[i];
                bool alreadyOff;
                try { alreadyOff = isOff(item); }
                catch (System.Exception) { FailedWrites++; continue; }
                if (alreadyOff) continue;
                try
                {
                    setOff(item, true);
                    masked.Add(item);
                }
                catch (System.Exception) { FailedWrites++; }
            }
            LastMaskedCount = masked.Count;
            return masked.Count;
        }

        /// <summary>A camera finished rendering: restore everything masked.</summary>
        internal int PostRender() => Restore();

        /// <summary>Switches every masked renderer back on; always empties the masked list.</summary>
        internal int Restore()
        {
            int restored = 0;
            for (int i = 0; i < masked.Count; i++)
            {
                try
                {
                    setOff(masked[i], false);
                    restored++;
                }
                catch (System.Exception) { FailedWrites++; }
            }
            masked.Clear();
            return restored;
        }
    }
}
