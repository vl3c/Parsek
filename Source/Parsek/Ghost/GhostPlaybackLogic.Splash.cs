using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>How a splash evaluation frame relates to the ghost's last one (G.10.1 rule 3).</summary>
    internal enum GhostSplashFrameMode
    {
        /// <summary>A normal step forward: edges are evaluated and may fire.</summary>
        Step = 0,
        /// <summary>The same playback UT as last time: nothing moved, nothing is evaluated.</summary>
        Hold = 1,
        /// <summary>No earlier evaluation: every part's wet flag is seeded from the pose, nothing fires.</summary>
        ReseedFirst = 2,
        /// <summary>The UT went backward (a loop wrap, a rewind, a seek): reseeded, nothing fires.</summary>
        ReseedBackward = 3,
        /// <summary>The step is longer than <see cref="GhostPlayback.SplashMaxStepSeconds"/>: reseeded, nothing fires.</summary>
        ReseedJump = 4,
    }

    /// <summary>What made a splash evaluation run (the firing line's <c>trigger=</c>).</summary>
    internal enum GhostSplashTrigger
    {
        /// <summary>A normal drawn frame: the dry to wet edge.</summary>
        Edge = 0,
        /// <summary>A ghost placed at its end (a row seam, a Destroyed ending, a loop copy's own end), with the end margin.</summary>
        End = 1,
        /// <summary>A part whose Destroyed event applies this frame, with the end margin.</summary>
        PartDestroyed = 2,
    }

    /// <summary>The scene a splash would be drawn in (owner question Q2).</summary>
    internal enum GhostSplashScene
    {
        Flight = 0,
        SpaceCenter = 1,
        TrackingStation = 2,
        Other = 3,
    }

    /// <summary>Where the root altitude sits against the splash band (G.10.1 rule 2).</summary>
    internal enum GhostSplashBand
    {
        Unknown = 0,
        Above = 1,
        In = 2,
        Below = 3,
    }

    /// <summary>Which velocity the splash speed and descent were read from.</summary>
    internal enum GhostSplashSpeedSource
    {
        None = 0,
        Positions = 1,
        Hold = 2,
        Orbit = 3,
        AltitudeStep = 4,
    }

    /// <summary>The ghost's speed and descent rate for one splash evaluation (one for every part).</summary>
    internal struct GhostSplashMotion
    {
        internal float speed;
        internal float descent;
        internal GhostSplashSpeedSource source;
    }

    /// <summary>One splash handed to <c>FXMonger.Splash</c>, for the firing line.</summary>
    internal struct GhostSplashFiring
    {
        internal uint pid;
        internal string partName;
        internal float speed;
        internal float descent;
        internal float maxDimension;
        internal bool fromDragCube;
        internal float howHard;
        internal float cameraDistance;
        internal double deepestAltitude;
        internal Vector3 position;
    }

    /// <summary>The candidates of one evaluation that did not splash, by the gate that refused them.</summary>
    internal struct GhostSplashRefusals
    {
        internal int slow;
        internal int cameraFar;
        internal int notSea;
        internal int notMainBody;
        internal int frameCap;
        internal int noFxMonger;
        internal int callFailed;
        internal string lastFailure;

        internal int Total => slow + cameraFar + notSea + notMainBody + frameCap + noFxMonger + callFailed;
    }

    /// <summary>
    /// The live reads the splash evaluation makes per part, behind an interface so the pure
    /// evaluation (<see cref="GhostPlaybackLogic.EvaluateGhostSplashParts"/>) runs headless with a
    /// fake. The engine's implementation keeps every Unity call in a NoInlining method.
    /// </summary>
    internal interface IGhostSplashWorld
    {
        /// <summary>
        /// The part's world box centre, its origin and the altitude of its deepest box corner (its
        /// centre for a kerbal) over the sea datum. False when the part is not drawn (destroyed,
        /// decoupled away, hidden): it is skipped and its wet flag kept.
        /// </summary>
        bool TryReadPart(GhostSplashPart part, out Vector3 boxCentreWorld, out Vector3 originWorld, out double deepestAltitude);

        /// <summary>Distance from a world point to <c>FlightGlobals.camera_position</c>.</summary>
        float CameraDistance(Vector3 point);

        /// <summary>Whether the ground under a world point is sea (at or below the datum, or unknown).</summary>
        bool IsSeaUnder(Vector3 point);

        /// <summary>Hands one splash to <c>FXMonger.Splash</c>. False with <paramref name="unavailable"/>
        /// set when no FXMonger is live, else false with the failure message when the call threw.</summary>
        bool TrySplash(Vector3 point, float howHard, out bool unavailable, out string failure);
    }

    // The ghost water splash, part parity P9 Y6 (design-part-ghost-parity.md G.10): stock's
    // PartBuoyancy dry -> wet edge per part, evaluated on the ghost's own geometry, and its
    // FXMonger.Splash strength. Pure; the engine side is GhostPlaybackEngine.Splash.cs.
    internal static partial class GhostPlaybackLogic
    {
        #region Owner defaults (G.10.7, rulings pending; each one flips here)

        /// <summary>
        /// Owner ruling Q1 (b), 2026-11-28, filmed in SCR-1 (run 2026-11-28_1619): a stock part
        /// destroyed by hitting the water draws ONLY the splash, never an explosion (seven stock
        /// parts, 15 to 300 m/s: one <c>FXMonger.Splash</c> each, no <c>Explode</c>). So a ghost
        /// part at or below the sea (its deepest point within the end margin of the datum, the sea
        /// under it, an ocean body) when its Destroyed part event applies, or when a Destroyed
        /// ending explodes it, plays no explosion; it splashes under the usual splash gates (and
        /// not at all when it already splashed). A part above the water explodes as before.
        /// Read by <see cref="ShouldReplaceExplosionWithSplash"/>; false restores answer (a).
        /// </summary>
        internal const bool GhostSplashReplacesWaterDeathExplosion = true;

        /// <summary>
        /// Whether a dying part's explosion is replaced by its splash (owner ruling Q1 b): only when
        /// it is in the water at its death and the ruling's flag is on.
        /// </summary>
        internal static bool ShouldReplaceExplosionWithSplash(bool destroyedInWater)
            => destroyedInWater && GhostSplashReplacesWaterDeathExplosion;

        /// <summary>
        /// Owner question Q3, answer (a): like stock, no splash during rails (on-rails) warp,
        /// where stock packs the vessels and no <c>PartBuoyancy</c> runs. Physics warp (up to 4x)
        /// evaluates. A crossing made under rails warp lands on a reseed afterwards and never
        /// splashes late.
        /// </summary>
        internal const bool GhostSplashOnRailsWarp = false;

        /// <summary>
        /// Owner question Q2, answer (a): a ghost splashes in the flight scene only. The Space
        /// Center draws none (stock simulates no vessel there and its 5000 m camera gate would
        /// refuse nearly every splash the KSC camera can see) and the Tracking Station has no ghost
        /// meshes. Returns null when the scene draws splashes, else the skip reason.
        /// </summary>
        internal static string ResolveGhostSplashSceneGate(GhostSplashScene scene)
        {
            switch (scene)
            {
                case GhostSplashScene.Flight: return null;
                case GhostSplashScene.SpaceCenter: return SplashGateKscScene;
                case GhostSplashScene.TrackingStation: return SplashGateTrackingStation;
                default: return SplashGateOtherScene;
            }
        }

        #endregion

        #region Stock constants

        /// <summary>Stock <c>PartBuoyancy</c>: a splash only when <c>localVelocityMag &gt; 2</c> m/s.</summary>
        internal const double StockSplashMinSpeedMps = 2.0;
        /// <summary>Stock <c>PartBuoyancy</c>: a splash only within 5000 m of <c>FlightGlobals.camera_position</c> (exclusive).</summary>
        internal const float StockSplashCameraMaxMeters = 5000f;
        /// <summary>Stock <c>PartBuoyancy</c>: <c>FXMonger.Splash(pos, num7 * 0.1f * maxDimension)</c>.</summary>
        internal const float StockSplashStrengthScale = 0.1f;
        /// <summary>Stock <c>PartBuoyancy.UpdateDisplacement</c>'s default <c>maxDimension</c> (no drag cube).</summary>
        internal const float StockSplashDefaultDimensionMeters = 1f;
        /// <summary>The drag cube stock reads for a part in its default state.</summary>
        internal const string SplashDefaultDragCubeName = "Default";

        #endregion

        #region Parsek gates

        /// <summary>The band's lead above the ghost's half size (G.10.1 rule 2).</summary>
        internal const double SplashBandTopMarginMeters = 50.0;
        /// <summary>Seconds of fall the band's top adds, so a 0.5 s step never jumps over it.</summary>
        internal const double SplashBandSpeedLeadSeconds = 0.5;
        /// <summary>The per-ghost cache is built only once the root is below this altitude over an ocean body.</summary>
        internal const double SplashCacheBuildCeilingMeters = 1000.0;
        /// <summary>The end margin's floor (G.10.1 rule 6).</summary>
        internal const double SplashEndMarginMinMeters = 1.0;
        /// <summary>The end margin's lead: this many seconds of descent.</summary>
        internal const double SplashEndMarginLeadSeconds = 0.1;

        internal const string SplashGateReseedFirst = "reseed-first";
        internal const string SplashGateReseedBackward = "reseed-backward";
        internal const string SplashGateReseedJump = "reseed-jump";
        internal const string SplashGateRailsWarp = "rails-warp";
        internal const string SplashGatePaused = "paused";
        internal const string SplashGateKscScene = "ksc-scene";
        internal const string SplashGateTrackingStation = "tracking-station";
        internal const string SplashGateOtherScene = "other-scene";
        internal const string SplashGateFxSuppressed = "fx-suppressed";
        internal const string SplashGateNoTransientEffects = "no-transient-effects";
        internal const string SplashGateNotMainBody = "not-main-body";
        internal const string SplashGateNoFxMonger = "no-fxmonger";
        internal const string SplashGateFrameCap = "frame-cap";
        internal const string SplashGateStockCallFailed = "stock-call-failed";
        internal const string SplashGateSlow = "slow";
        internal const string SplashGateCameraFar = "camera-far";
        internal const string SplashGateNotSea = "not-sea";

        /// <summary>The literal a flight asserts on; no gate line contains it.</summary>
        internal const string GhostSplashLinePrefix = "Ghost splash: ";
        internal const string GhostSplashGateLinePrefix = "Ghost splash gate: ";

        #endregion

        #region Decisions

        /// <summary>
        /// The per-ghost gates before any geometry is read, in order: FX suppressed (warp above
        /// 10x, or an unwatched ghost past the full fidelity range), no transient effects (a seek, a
        /// hidden prime, a watch sync), the scene (Q2), rails warp (Q3), the pause menu. Null when
        /// the ghost is evaluated, else the reason. The first two are standing conditions the
        /// caller does not log.
        /// </summary>
        internal static string ShouldEvaluateGhostSplash(
            GhostSplashScene scene, bool suppressVisualFx, bool allowTransientEffects, bool paused, bool railsWarp)
        {
            if (suppressVisualFx) return SplashGateFxSuppressed;
            if (!allowTransientEffects) return SplashGateNoTransientEffects;
            string sceneGate = ResolveGhostSplashSceneGate(scene);
            if (sceneGate != null) return sceneGate;
            if (railsWarp && !GhostSplashOnRailsWarp) return SplashGateRailsWarp;
            if (paused) return SplashGatePaused;
            return null;
        }

        /// <summary>
        /// The continuity rule (G.10.1 rule 3): no earlier evaluation, a backward UT or a step
        /// longer than <paramref name="maxStepSeconds"/> reseeds; the same UT holds; else a step.
        /// A NaN current UT holds (nothing is evaluated).
        /// </summary>
        internal static GhostSplashFrameMode ResolveSplashFrameMode(double lastUT, double ut, double maxStepSeconds)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut)) return GhostSplashFrameMode.Hold;
            if (double.IsNaN(lastUT) || double.IsInfinity(lastUT)) return GhostSplashFrameMode.ReseedFirst;
            if (ut < lastUT) return GhostSplashFrameMode.ReseedBackward;
            if (ut == lastUT) return GhostSplashFrameMode.Hold;
            if (ut - lastUT > maxStepSeconds) return GhostSplashFrameMode.ReseedJump;
            return GhostSplashFrameMode.Step;
        }

        internal static bool IsSplashReseed(GhostSplashFrameMode mode)
            => mode == GhostSplashFrameMode.ReseedFirst || mode == GhostSplashFrameMode.ReseedBackward
               || mode == GhostSplashFrameMode.ReseedJump;

        internal static string SplashReseedReason(GhostSplashFrameMode mode)
        {
            switch (mode)
            {
                case GhostSplashFrameMode.ReseedFirst: return SplashGateReseedFirst;
                case GhostSplashFrameMode.ReseedBackward: return SplashGateReseedBackward;
                case GhostSplashFrameMode.ReseedJump: return SplashGateReseedJump;
                default: return null;
            }
        }

        /// <summary>
        /// Where the root altitude sits against the band <c>[-extent, extent + 50 m + speed * 0.5 s]</c>.
        /// A NaN altitude or extent is Unknown (nothing is evaluated); a NaN or negative speed adds no lead.
        /// </summary>
        internal static GhostSplashBand ClassifySplashBand(double rootAltitude, double extent, double speed)
        {
            if (double.IsNaN(rootAltitude) || double.IsInfinity(rootAltitude) || double.IsNaN(extent)
                || double.IsInfinity(extent))
                return GhostSplashBand.Unknown;
            double e = extent < 0.0 ? 0.0 : extent;
            double lead = double.IsNaN(speed) || double.IsInfinity(speed) || speed < 0.0
                ? 0.0 : speed * SplashBandSpeedLeadSeconds;
            if (rootAltitude > e + SplashBandTopMarginMeters + lead) return GhostSplashBand.Above;
            if (rootAltitude < -e) return GhostSplashBand.Below;
            return GhostSplashBand.In;
        }

        /// <summary>
        /// The altitude of the lowest of the 8 corners of a box whose centre is at
        /// <paramref name="centreAltitude"/>: <c>centre - 0.5 * (|up . X| sx + |up . Y| sy + |up . Z| sz)</c>,
        /// the dots taken with the part's world axes (scaled as its local-to-world matrix scales
        /// them). Exactly stock's 8-corner minimum for a box small next to the body's radius.
        /// </summary>
        internal static double DeepestBoxCornerAltitude(
            double centreAltitude, double upDotX, double upDotY, double upDotZ, Vector3 size)
        {
            return centreAltitude - 0.5 * (Math.Abs(upDotX) * Math.Abs(size.x)
                                           + Math.Abs(upDotY) * Math.Abs(size.y)
                                           + Math.Abs(upDotZ) * Math.Abs(size.z));
        }

        /// <summary>The re-arm hysteresis floor: a wet part must rise this far clear of the datum to go dry.</summary>
        internal const double SplashRearmMinMeters = 0.5;
        /// <summary>The re-arm hysteresis as a fraction of the part's own size (stock's <c>maxDimension</c>).</summary>
        internal const double SplashRearmSizeFraction = 0.25;

        /// <summary>
        /// How far a wet part's deepest point must rise above the datum before it goes dry and may
        /// splash again: <c>max(0.5 m, 0.25 * maxDimension)</c>. Stock re-arms only when the part is
        /// clear of the water, which a floating part never is; a ghost reads its pose from
        /// interpolated recorded samples, whose waterline jitters by centimetres to decimetres (SPL-1
        /// `2026-11-28_1642`: parts at -0.06..0.00 crossing 0 every few frames), and a large part rocks
        /// further, so the clearance scales with size. A NaN size gives the floor.
        /// </summary>
        internal static double SplashRearmClearance(float maxDimension)
        {
            if (float.IsNaN(maxDimension) || float.IsInfinity(maxDimension) || maxDimension <= 0f)
                return SplashRearmMinMeters;
            return Math.Max(SplashRearmMinMeters, SplashRearmSizeFraction * maxDimension);
        }

        /// <summary>
        /// Stock's per-part edge with the re-arm hysteresis: a dry part goes wet when its deepest
        /// point is at or below <paramref name="margin"/> over the datum (0 on a normal frame, the end
        /// margin at an end) and that is a candidate; a wet part stays wet and quiet until its deepest
        /// point rises above <paramref name="rearmClearance"/> (<see cref="SplashRearmClearance"/>),
        /// then it is dry and can splash again. A NaN depth keeps the flag.
        /// </summary>
        internal static bool ResolveSplashEdge(
            bool wasWet, double deepestAltitude, double margin, double rearmClearance, out bool candidate)
        {
            candidate = false;
            if (double.IsNaN(deepestAltitude)) return wasWet;
            if (wasWet)
            {
                double clear = double.IsNaN(rearmClearance) ? SplashRearmMinMeters : rearmClearance;
                return deepestAltitude <= clear;
            }
            double m = double.IsNaN(margin) ? 0.0 : margin;
            bool wet = deepestAltitude <= m;
            candidate = wet;
            return wet;
        }

        /// <summary>
        /// A reseeded part's wet flag: wet when its deepest point is within its re-arm clearance of
        /// the datum, so a part that appears at the waterline (a ghost already afloat) is not armed
        /// to splash on the next frame's jitter. Only on a first evaluation
        /// (<paramref name="firstEvaluation"/>: a new ghost, the successor row of a seam whose end
        /// margin already splashed it) the end margin widens it; a jump or a backward step reseeds a
        /// ghost that may be diving at the water, which must stay armed (a 250 m/s dive reseeding
        /// 20 m up after a rails warp exit still splashes). A NaN depth keeps the flag.
        /// </summary>
        internal static bool ResolveSplashReseedWet(
            bool wasWet, double deepestAltitude, double rearmClearance, double endMargin, bool firstEvaluation)
        {
            if (double.IsNaN(deepestAltitude)) return wasWet;
            double clear = double.IsNaN(rearmClearance) ? SplashRearmMinMeters : rearmClearance;
            double end = firstEvaluation && !double.IsNaN(endMargin) ? endMargin : 0.0;
            return deepestAltitude <= Math.Max(clear, end);
        }

        /// <summary>
        /// The descent rate at <paramref name="ut"/> from a trajectory's own samples: the altitude
        /// step between the last sample at or before it and the one before, in m/s (positive down).
        /// NaN when there are not two samples, they are on different bodies or at one UT, or either
        /// sits in a Relative track section (whose altitude field is an anchor-local metre offset).
        /// For a scene with no per-frame velocity (the Space Center).
        /// </summary>
        internal static double EstimateSplashDescentFromPoints(
            IList<TrajectoryPoint> points, IList<TrackSection> sections, double ut)
        {
            if (points == null || points.Count < 2) return double.NaN;
            int lo = 0, hi = points.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (points[mid].ut <= ut) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (found < 1) return double.NaN;
            TrajectoryPoint a = points[found - 1], b = points[found];
            double dt = b.ut - a.ut;
            if (!(dt > 0.0) || !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)) return double.NaN;
            if (IsRelativeSectionAt(sections, a.ut) || IsRelativeSectionAt(sections, b.ut)) return double.NaN;
            return (a.altitude - b.altitude) / dt;
        }

        private static bool IsRelativeSectionAt(IList<TrackSection> sections, double ut)
        {
            if (sections == null) return false;
            for (int i = 0; i < sections.Count; i++)
                if (sections[i].referenceFrame == ReferenceFrame.Relative
                    && ut >= sections[i].startUT && ut <= sections[i].endUT)
                    return true;
            return false;
        }

        /// <summary>
        /// The Space Center's Destroyed-ending line: the explosion it plays, or, when every part
        /// left was in the water (owner ruling Q1 b with Q2 a) or flies on in a piece, that nothing is drawn.
        /// </summary>
        internal static string FormatKscEndingLine(int recIdx, string vesselName, float vesselLength, bool onlyWater,
            bool allCarriedOn = false)
        {
            var ic = CultureInfo.InvariantCulture;
            string head = allCarriedOn
                ? "Ending for ghost #" + recIdx.ToString(ic) + " \"" + (vesselName ?? "?") + "\": nothing drawn"
                  + " (every part left flies on in a piece of the breakup)"
                : onlyWater
                ? "Ending for ghost #" + recIdx.ToString(ic) + " \"" + (vesselName ?? "?") + "\" in the water: nothing drawn"
                  + " (no splash in the Space Center, no explosion in the water, owner ruling Q1 2026-11-28)"
                : "Explosion for ghost #" + recIdx.ToString(ic) + " \"" + (vesselName ?? "?") + "\"";
            return head + " vesselLength=" + vesselLength.ToString("F1", ic) + "m";
        }

        /// <summary>
        /// Stock's <c>maxDimension</c> (decompiled <c>PartBuoyancy.UpdateDisplacement</c>,
        /// <c>PartBuoyancy.il:696-726</c>): <c>x</c>, raised to <c>y</c> when <c>y</c> is larger, then
        /// a second compare that tests <c>y</c> again and would store <c>z</c>; after the first
        /// compare <c>y</c> can never beat the running value, so the result is <c>max(x, y)</c> and
        /// <c>z</c> never wins. Copied with the quirk.
        /// </summary>
        internal static float StockSplashMaxDimension(Vector3 size)
        {
            float maxDimension = size.x;
            if (size.y > maxDimension) maxDimension = size.y;
            if (size.y > maxDimension) maxDimension = size.z;
            return maxDimension;
        }

        /// <summary>
        /// The <c>howHard</c> stock hands <c>FXMonger.Splash</c>: <c>descent * 0.1f * maxDimension</c>
        /// in float, unclamped (FXMonger clamps it to [0, 1]). A NaN descent reads as 0.
        /// </summary>
        internal static float StockSplashStrength(float descent, float maxDimension)
        {
            float d = float.IsNaN(descent) ? 0f : descent;
            return d * StockSplashStrengthScale * maxDimension;
        }

        /// <summary>Stock's speed gate: strictly above 2 m/s. NaN fails.</summary>
        internal static bool PassesStockSplashSpeedGate(double speed) => speed > StockSplashMinSpeedMps;

        /// <summary>Stock's camera gate: strictly inside 5000 m. NaN fails.</summary>
        internal static bool PassesSplashCameraGate(float cameraDistance) => cameraDistance < StockSplashCameraMaxMeters;

        /// <summary>
        /// The end margin (G.10.1 rule 6): <c>max(1 m, descent * 0.1 s)</c>; a NaN or upward descent
        /// gives the floor.
        /// </summary>
        internal static double SplashEndMargin(double descent)
        {
            if (double.IsNaN(descent) || double.IsInfinity(descent)) return SplashEndMarginMinMeters;
            return Math.Max(SplashEndMarginMinMeters, descent * SplashEndMarginLeadSeconds);
        }

        /// <summary>
        /// The splash prefab FXMonger plays for <paramref name="howHard"/> of <paramref name="count"/>
        /// (decompiled <c>FXMonger.splash</c>, 1029-1030: <c>splashes[(int)(Clamp01(h) * (n - 1))]</c>).
        /// A NaN strength reads as 0 (Parsek never passes one); -1 with no prefab.
        /// </summary>
        internal static int ResolveSplashPrefabIndex(float howHard, int count)
        {
            if (count <= 0) return -1;
            float h = float.IsNaN(howHard) ? 0f : (howHard < 0f ? 0f : (howHard > 1f ? 1f : howHard));
            return (int)(h * (float)(count - 1));
        }

        /// <summary>
        /// The ghost's speed and descent for this evaluation: the surface velocity when its source
        /// is known (its magnitude and its component along <paramref name="downAxis"/>); otherwise
        /// the descent from the root altitude step since the last evaluation and the recorded
        /// velocity's magnitude; with neither, the recorded speed and a NaN descent.
        /// </summary>
        internal static GhostSplashMotion ResolveSplashMotion(
            GhostSurfaceVelocitySource surfaceSource, Vector3 surfaceVelocity, Vector3 recordedVelocity,
            Vector3 downAxis, double lastRootAltitude, double rootAltitude, double lastUT, double ut)
        {
            var motion = new GhostSplashMotion();
            if (surfaceSource != GhostSurfaceVelocitySource.None)
            {
                motion.speed = surfaceVelocity.magnitude;
                motion.descent = Vector3.Dot(surfaceVelocity, downAxis);
                motion.source = surfaceSource == GhostSurfaceVelocitySource.Positions ? GhostSplashSpeedSource.Positions
                    : surfaceSource == GhostSurfaceVelocitySource.SurfaceHold ? GhostSplashSpeedSource.Hold
                    : GhostSplashSpeedSource.Orbit;
                return motion;
            }
            motion.speed = recordedVelocity.magnitude;
            double dt = ut - lastUT;
            if (dt > 0.0 && !double.IsNaN(lastRootAltitude) && !double.IsNaN(rootAltitude)
                && !double.IsInfinity(lastRootAltitude) && !double.IsInfinity(rootAltitude))
            {
                motion.descent = (float)((lastRootAltitude - rootAltitude) / dt);
                motion.source = GhostSplashSpeedSource.AltitudeStep;
            }
            else
            {
                motion.descent = float.NaN;
                motion.source = GhostSplashSpeedSource.None;
            }
            return motion;
        }

        internal static string SplashSpeedSourceToken(GhostSplashSpeedSource source)
        {
            switch (source)
            {
                case GhostSplashSpeedSource.Positions: return "positions";
                case GhostSplashSpeedSource.Hold: return "hold";
                case GhostSplashSpeedSource.Orbit: return "orbit";
                case GhostSplashSpeedSource.AltitudeStep: return "altitude-step";
                default: return "none";
            }
        }

        internal static string SplashTriggerToken(GhostSplashTrigger trigger)
        {
            switch (trigger)
            {
                case GhostSplashTrigger.End: return "end";
                case GhostSplashTrigger.PartDestroyed: return "part-destroyed";
                default: return "edge";
            }
        }

        /// <summary>
        /// Which of a prefab's drag cubes sizes a part: the one named <c>Default</c>, else the only
        /// one, else the first (a deployable's weights follow its module state in stock; the first
        /// cube is a named residual). -1 with no cube.
        /// </summary>
        internal static int ChooseSplashDragCube(IList<string> cubeNames)
        {
            if (cubeNames == null || cubeNames.Count == 0) return -1;
            for (int i = 0; i < cubeNames.Count; i++)
                if (string.Equals(cubeNames[i], SplashDefaultDragCubeName, StringComparison.Ordinal))
                    return i;
            return 0;
        }

        /// <summary>
        /// Whether a dying part is in the water (owner ruling Q1 b): its deepest point at or below
        /// <paramref name="margin"/> over the sea datum (the end margin, <see cref="SplashEndMargin"/>)
        /// with the sea under it, on an ocean body. A NaN depth is not in the water.
        /// </summary>
        internal static bool IsPartDestroyedInWater(bool oceanBody, double deepestAltitude, double margin, bool seaUnder)
        {
            if (!oceanBody || !seaUnder || double.IsNaN(deepestAltitude)) return false;
            double m = double.IsNaN(margin) ? 0.0 : margin;
            return deepestAltitude <= m;
        }

        /// <summary>The explosion-suppressed line of a part that died in the water (owner ruling Q1 b).</summary>
        internal static string FormatWaterDeathExplosionSuppressedLine(
            string context, uint pid, string partName, double deepestAltitude)
        {
            var ic = CultureInfo.InvariantCulture;
            return "Ghost explosion suppressed: " + (context ?? "?") + " pid=" + pid.ToString(ic)
                + " part='" + (partName ?? "?") + "'"
                + (double.IsNaN(deepestAltitude) ? "" : " deepest=" + deepestAltitude.ToString("F2", ic))
                + " reason=destroyed-in-water (stock shows only the splash, owner ruling Q1 2026-11-28)";
        }

        /// <summary>Whether a part name is an EVA kerbal (stock measures its depth at its centre).</summary>
        internal static bool IsSplashKerbalPartName(string partName)
            => GhostKerbalHead.IsKerbalPart(partName);

        #endregion

        #region Part size lookup

        /// <summary>A part's drag cube box in part space; <c>found</c> false is stock's 1 m default.</summary>
        internal struct GhostSplashBox
        {
            internal Vector3 center;
            internal Vector3 size;
            internal bool found;
        }

        /// <summary>The prefab drag cube lookup seam (the default reads <c>PartLoader</c>).</summary>
        internal delegate GhostSplashBox? SplashBoxLookup(string partName);

        // Per part name for the process: prefab drag cubes never change after the game loads.
        private static readonly Dictionary<string, GhostSplashBox> splashBoxByPartName =
            new Dictionary<string, GhostSplashBox>(StringComparer.Ordinal);

        /// <summary>
        /// A part's box, looked up once per part name for the process: the lookup's cube, or a
        /// 1 m box at the part origin (stock's default) when it finds none. A lookup passed in
        /// (tests) is never cached.
        /// </summary>
        internal static GhostSplashBox ResolveSplashPartBox(string partName, SplashBoxLookup lookup = null)
        {
            string key = partName ?? string.Empty;
            if (lookup == null && splashBoxByPartName.TryGetValue(key, out GhostSplashBox cached))
                return cached;
            GhostSplashBox? found = (lookup ?? DefaultSplashBoxLookup)(partName);
            GhostSplashBox box = found.HasValue && found.Value.found && IsUsableSplashBoxSize(found.Value.size)
                ? found.Value
                : DefaultSplashBox();
            if (lookup == null) splashBoxByPartName[key] = box;
            return box;
        }

        internal static GhostSplashBox DefaultSplashBox() => new GhostSplashBox
        {
            center = Vector3.zero,
            size = new Vector3(StockSplashDefaultDimensionMeters, StockSplashDefaultDimensionMeters,
                StockSplashDefaultDimensionMeters),
            found = false,
        };

        /// <summary>
        /// The box of a part resized with a resize mod: the prefab's cube, grown about the part
        /// origin. Stock's 1 m default stands for a part without a cube, so it does not grow.
        /// </summary>
        internal static GhostSplashBox ScaleSplashBox(GhostSplashBox box, Vector3 partScale)
            => box.found
                ? new GhostSplashBox
                {
                    center = Vector3.Scale(box.center, partScale),
                    size = Vector3.Scale(box.size, partScale),
                    found = true,
                }
                : box;

        internal static bool IsUsableSplashBoxSize(Vector3 size)
            => size.x > 0f && size.y > 0f && size.z > 0f
               && !float.IsNaN(size.x) && !float.IsNaN(size.y) && !float.IsNaN(size.z)
               && !float.IsInfinity(size.x) && !float.IsInfinity(size.y) && !float.IsInfinity(size.z);

        internal static int SplashBoxCacheCountForTesting => splashBoxByPartName.Count;

        private static GhostSplashBox? DefaultSplashBoxLookup(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            try
            {
                AvailablePart info = PartLoader.getPartInfoByName(partName);
                DragCubeList cubes = info?.partPrefab?.DragCubes;
                if (cubes == null || cubes.None || cubes.Cubes == null || cubes.Cubes.Count == 0) return null;
                var names = new List<string>(cubes.Cubes.Count);
                for (int i = 0; i < cubes.Cubes.Count; i++)
                    names.Add(cubes.Cubes[i]?.Name);
                int pick = ChooseSplashDragCube(names);
                DragCube cube = pick >= 0 ? cubes.Cubes[pick] : null;
                if (cube == null) return null;
                return new GhostSplashBox { center = cube.Center, size = cube.Size, found = true };
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("SplashFx", "splash-box-lookup-failed-" + partName,
                    "Drag cube lookup for '" + partName + "' threw " + ex.GetType().Name + ": " + ex.Message
                    + "; using stock's 1 m default", 30.0);
                return null;
            }
        }

        #endregion

        #region Evaluation

        /// <summary>
        /// One splash evaluation over a ghost's parts (G.10.1 rules 3 to 5), pure over
        /// <paramref name="world"/>. A reseed sets every drawn part's wet flag from its pose and
        /// fires nothing. Otherwise each drawn part takes stock's edge (with the end margin for
        /// <see cref="GhostSplashTrigger.End"/>, and for a part listed in <paramref name="dyingPids"/>,
        /// whose Destroyed event applies this frame); a candidate splashes only past stock's speed
        /// gate, on the main body, within the camera range, over the sea, and under the per-frame
        /// cap, in that order; a candidate a gate refuses stays wet (that crossing's answer).
        /// <paramref name="frameSplashCount"/> is the engine's count of splashes this frame across
        /// every ghost. Returns the number fired.
        /// </summary>
        internal static int EvaluateGhostSplashParts(
            GhostSplashInfo info,
            IGhostSplashWorld world,
            GhostSplashFrameMode mode,
            GhostSplashTrigger trigger,
            GhostSplashMotion motion,
            bool onMainBody,
            IList<uint> dyingPids,
            ref int frameSplashCount,
            int maxSplashesPerFrame,
            List<GhostSplashFiring> fired,
            ref GhostSplashRefusals refused)
        {
            if (info?.parts == null || world == null || mode == GhostSplashFrameMode.Hold) return 0;
            if (info.allDry)
            {
                for (int i = 0; i < info.parts.Length; i++)
                    if (info.parts[i] != null) info.parts[i].wet = false;
                info.allDry = false;
            }
            bool reseed = IsSplashReseed(mode);
            double endMargin = SplashEndMargin(motion.descent);
            int count = 0;
            for (int i = 0; i < info.parts.Length; i++)
            {
                GhostSplashPart part = info.parts[i];
                if (part == null) continue;
                if (!world.TryReadPart(part, out Vector3 centre, out Vector3 origin, out double deepest)) continue;
                double rearm = SplashRearmClearance(part.maxDimension);
                if (reseed)
                {
                    part.wet = ResolveSplashReseedWet(part.wet, deepest, rearm, endMargin,
                        mode == GhostSplashFrameMode.ReseedFirst);
                    continue;
                }
                double margin = trigger == GhostSplashTrigger.End || ContainsPid(dyingPids, part.pid)
                    ? endMargin : 0.0;
                part.wet = ResolveSplashEdge(part.wet, deepest, margin, rearm, out bool candidate);
                if (!candidate) continue;

                if (!PassesStockSplashSpeedGate(motion.speed)) { refused.slow++; continue; }
                if (!onMainBody) { refused.notMainBody++; continue; }
                float camDist = world.CameraDistance(origin);
                if (!PassesSplashCameraGate(camDist)) { refused.cameraFar++; continue; }
                if (!world.IsSeaUnder(centre)) { refused.notSea++; continue; }
                if (frameSplashCount >= maxSplashesPerFrame) { refused.frameCap++; continue; }

                float howHard = StockSplashStrength(motion.descent, part.maxDimension);
                if (!world.TrySplash(centre, howHard, out bool unavailable, out string failure))
                {
                    if (unavailable) refused.noFxMonger++;
                    else { refused.callFailed++; refused.lastFailure = failure; }
                    continue;
                }
                frameSplashCount++;
                count++;
                fired?.Add(new GhostSplashFiring
                {
                    pid = part.pid,
                    partName = part.partName,
                    speed = motion.speed,
                    descent = motion.descent,
                    maxDimension = part.maxDimension,
                    fromDragCube = part.fromDragCube,
                    howHard = howHard,
                    cameraDistance = camDist,
                    deepestAltitude = deepest,
                    position = centre,
                });
            }
            return count;
        }

        /// <summary>The refused-candidates gate line's <c>reason=</c>: the most telling refusal present.</summary>
        internal static string SplashRefusalLeadReason(in GhostSplashRefusals r)
        {
            if (r.callFailed > 0) return SplashGateStockCallFailed;
            if (r.noFxMonger > 0) return SplashGateNoFxMonger;
            if (r.frameCap > 0) return SplashGateFrameCap;
            if (r.notMainBody > 0) return SplashGateNotMainBody;
            if (r.cameraFar > 0) return SplashGateCameraFar;
            if (r.notSea > 0) return SplashGateNotSea;
            if (r.slow > 0) return SplashGateSlow;
            return "none";
        }

        /// <summary>
        /// Owner ruling Q1 (b): the dying parts of a ghost that are in the water at this pose, into
        /// <paramref name="into"/>: the parts listed in <paramref name="dyingPids"/>, or every part at a
        /// Destroyed ending (<paramref name="destroyedEnd"/>), whose deepest point is within
        /// <paramref name="margin"/> of the datum with the sea under it. The cheap depth test runs
        /// first; the ground height (a terrain query) only for a part that passes it. Returns the
        /// number added. Pure over <paramref name="world"/>.
        /// </summary>
        internal static int JudgeWaterDeaths(
            IGhostSplashWorld world, GhostSplashInfo info, IList<uint> dyingPids, bool destroyedEnd,
            double margin, HashSet<uint> into)
        {
            if (world == null || info?.parts == null || into == null) return 0;
            if (!destroyedEnd && (dyingPids == null || dyingPids.Count == 0)) return 0;
            int added = 0;
            for (int i = 0; i < info.parts.Length; i++)
            {
                GhostSplashPart part = info.parts[i];
                if (part == null || (!destroyedEnd && !ContainsPid(dyingPids, part.pid))) continue;
                if (!world.TryReadPart(part, out Vector3 centre, out _, out double deepest)) continue;
                double m = double.IsNaN(margin) ? 0.0 : margin;
                if (!(deepest <= m)) continue;
                if (!IsPartDestroyedInWater(true, deepest, m, world.IsSeaUnder(centre))) continue;
                if (into.Add(part.pid)) added++;
            }
            return added;
        }

        /// <summary>
        /// The live depth read of a ghost part against <paramref name="body"/>: its world box centre,
        /// origin and deepest box corner altitude (its centre for a kerbal). False when the part is
        /// not drawn. Shared by the flight engine and the Space Center.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryReadSplashPartLive(
            GhostSplashPart part, CelestialBody body, out Vector3 boxCentreWorld, out Vector3 originWorld,
            out double deepestAltitude)
        {
            boxCentreWorld = Vector3.zero;
            originWorld = Vector3.zero;
            deepestAltitude = double.NaN;
            Transform t = part?.transform;
            if (t == null || body == null || !t.gameObject.activeInHierarchy) return false;
            originWorld = t.position;
            boxCentreWorld = t.TransformPoint(part.boxCenter);
            Vector3d radial = (Vector3d)boxCentreWorld - body.position;
            double centreAltitude = radial.magnitude - body.Radius;
            if (part.kerbal)
            {
                deepestAltitude = centreAltitude;
                return true;
            }
            Vector3 up = (Vector3)radial.normalized;
            deepestAltitude = DeepestBoxCornerAltitude(
                centreAltitude,
                Vector3.Dot(up, t.TransformVector(Vector3.right)),
                Vector3.Dot(up, t.TransformVector(Vector3.up)),
                Vector3.Dot(up, t.TransformVector(Vector3.forward)),
                part.boxSize);
            return true;
        }

        /// <summary>
        /// Whether the ground under a world point is sea (Y3's spray rule): a ghost far from the
        /// active vessel can be over land with no terrain built under it, so the ground height is
        /// read, and an unknown height keeps the sea.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool IsSeaUnderLive(CelestialBody body, Vector3 point)
        {
            double ground = double.NaN;
            try
            {
                if (body != null && body.pqsController != null)
                {
                    Vector3d p = point;
                    ground = body.TerrainAltitude(body.GetLatitude(p), body.GetLongitude(p));
                }
            }
            catch (Exception) { ground = double.NaN; }
            return IsSeaUnderWaterSprayPoint(ground);
        }

        /// <summary>The body name of the trajectory point at or before <paramref name="ut"/> (the first point's before it).</summary>
        internal static string SplashBodyNameAtUT(IList<TrajectoryPoint> points, double ut)
        {
            if (points == null || points.Count == 0) return null;
            int lo = 0, hi = points.Count - 1, found = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (points[mid].ut <= ut) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return points[found].bodyName;
        }

        /// <summary>
        /// Whether a loop's pause window evaluates its end splash this frame: only on its first
        /// frame (the anchor resolved, the parts not yet hidden by the pause, no explosion fired),
        /// so a long pause does not judge the same end every frame.
        /// </summary>
        internal static bool ShouldEvaluateLoopPauseEndSplash(bool anchorRetired, bool pauseHidden, bool explosionFired)
            => !anchorRetired && !pauseHidden && !explosionFired;

        /// <summary>Marks every part dry (the ghost rose above the band) without touching the list again until it returns.</summary>
        internal static void MarkGhostSplashAllDry(GhostSplashInfo info)
        {
            if (info == null || info.allDry) return;
            for (int i = 0; i < info.parts.Length; i++)
                if (info.parts[i] != null) info.parts[i].wet = false;
            info.allDry = true;
        }

        private static bool ContainsPid(IList<uint> pids, uint pid)
        {
            if (pids == null) return false;
            for (int i = 0; i < pids.Count; i++)
                if (pids[i] == pid) return true;
            return false;
        }

        /// <summary>The ghost's half size: the largest root-to-box-corner distance over its parts.</summary>
        internal static double ComputeGhostSplashExtent(IList<Vector3> partOffsetsFromRoot, IList<Vector3> boxSizes)
        {
            double extent = 0.0;
            if (partOffsetsFromRoot == null || boxSizes == null) return extent;
            int n = Math.Min(partOffsetsFromRoot.Count, boxSizes.Count);
            for (int i = 0; i < n; i++)
            {
                double e = partOffsetsFromRoot[i].magnitude + 0.5 * boxSizes[i].magnitude;
                if (!double.IsNaN(e) && e > extent) extent = e;
            }
            return extent;
        }

        #endregion

        #region Log lines

        /// <summary>
        /// The firing line, one per ghost per firing frame: <c>Ghost splash: ghost #N "vessel"
        /// cycle=C ut=U trigger=T fired=K skipped=S speedSource=X route=fxmonger</c>, then per
        /// splash <c>[pid= part= speed= descent= maxDim= dimSource= howHard= prefabIndex=I/n
        /// camDist= deepest= pos=(x,y,z)]</c>, with <c>reason=destroyed-in-water</c> before the
        /// bracket's end for a part that died in the water (its explosion replaced, owner ruling
        /// Q1 b). Invariant culture.
        /// </summary>
        internal static string FormatGhostSplashLine(
            int recIdx, string vesselName, long cycle, double ut, GhostSplashTrigger trigger,
            IList<GhostSplashFiring> fired, int skipped, GhostSplashSpeedSource speedSource, int prefabCount,
            ICollection<uint> waterDeathPids = null)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(160);
            sb.Append(GhostSplashLinePrefix)
                .Append("ghost #").Append(recIdx.ToString(ic))
                .Append(" \"").Append(vesselName ?? "?").Append("\"")
                .Append(" cycle=").Append(cycle.ToString(ic))
                .Append(" ut=").Append(ut.ToString("F2", ic))
                .Append(" trigger=").Append(SplashTriggerToken(trigger))
                .Append(" fired=").Append((fired?.Count ?? 0).ToString(ic))
                .Append(" skipped=").Append(skipped.ToString(ic))
                .Append(" speedSource=").Append(SplashSpeedSourceToken(speedSource))
                .Append(" route=fxmonger");
            if (fired != null)
            {
                for (int i = 0; i < fired.Count; i++)
                {
                    GhostSplashFiring f = fired[i];
                    sb.Append(" [pid=").Append(f.pid.ToString(ic))
                        .Append(" part='").Append(f.partName ?? "?").Append("'")
                        .Append(" speed=").Append(f.speed.ToString("F1", ic))
                        .Append(" descent=").Append(f.descent.ToString("F1", ic))
                        .Append(" maxDim=").Append(f.maxDimension.ToString("F2", ic))
                        .Append(" dimSource=").Append(f.fromDragCube ? "dragcube" : "default")
                        .Append(" howHard=").Append(f.howHard.ToString("F3", ic))
                        .Append(" prefabIndex=").Append(ResolveSplashPrefabIndex(f.howHard, prefabCount).ToString(ic))
                        .Append("/").Append(prefabCount.ToString(ic))
                        .Append(" camDist=").Append(f.cameraDistance.ToString("F0", ic))
                        .Append(" deepest=").Append(f.deepestAltitude.ToString("F2", ic))
                        .Append(" pos=(").Append(f.position.x.ToString("F1", ic))
                        .Append(",").Append(f.position.y.ToString("F1", ic))
                        .Append(",").Append(f.position.z.ToString("F1", ic)).Append(")");
                    if (waterDeathPids != null && waterDeathPids.Contains(f.pid))
                        sb.Append(" reason=destroyed-in-water");
                    sb.Append("]");
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// A gate line: <c>Ghost splash gate: ghost #N "vessel" reason=R</c> plus
        /// <paramref name="detail"/> when given. Never contains the firing line's literal.
        /// </summary>
        internal static string FormatGhostSplashGateLine(int recIdx, string vesselName, string reason, string detail)
        {
            var ic = CultureInfo.InvariantCulture;
            return GhostSplashGateLinePrefix + "ghost #" + recIdx.ToString(ic) + " \"" + (vesselName ?? "?")
                + "\" reason=" + (reason ?? "none") + (string.IsNullOrEmpty(detail) ? "" : " " + detail);
        }

        /// <summary>The detail of a reseed gate line: the step that caused it.</summary>
        internal static string FormatGhostSplashReseedDetail(double lastUT, double ut, string trigger)
        {
            var ic = CultureInfo.InvariantCulture;
            string dt = double.IsNaN(lastUT) ? "none" : (ut - lastUT).ToString("F3", ic);
            return "dt=" + dt + " ut=" + ut.ToString("F2", ic) + " trigger=" + trigger;
        }

        /// <summary>The detail of a refused-candidates gate line: every count by gate.</summary>
        internal static string FormatGhostSplashRefusalDetail(in GhostSplashRefusals r, double ut, GhostSplashTrigger trigger)
        {
            var ic = CultureInfo.InvariantCulture;
            return "ut=" + ut.ToString("F2", ic) + " trigger=" + SplashTriggerToken(trigger)
                + " slow=" + r.slow.ToString(ic)
                + " camera-far=" + r.cameraFar.ToString(ic)
                + " not-sea=" + r.notSea.ToString(ic)
                + " not-main-body=" + r.notMainBody.ToString(ic)
                + " frame-cap=" + r.frameCap.ToString(ic)
                + " no-fxmonger=" + r.noFxMonger.ToString(ic)
                + " stock-call-failed=" + r.callFailed.ToString(ic)
                + (r.lastFailure != null ? " failure='" + r.lastFailure + "'" : "");
        }

        /// <summary>The one cache build line per ghost.</summary>
        internal static string FormatGhostSplashBuildLine(int recIdx, string vesselName, GhostSplashInfo info)
        {
            var ic = CultureInfo.InvariantCulture;
            return "Ghost splash info built for ghost #" + recIdx.ToString(ic) + " \"" + (vesselName ?? "?") + "\":"
                + " parts=" + (info?.parts?.Length ?? 0).ToString(ic)
                + " kerbals=" + (info?.kerbalParts ?? 0).ToString(ic)
                + " extent=" + (info?.extent ?? 0.0).ToString("F2", ic)
                + " dragcube=" + (info?.dragCubeParts ?? 0).ToString(ic)
                + " default=" + (info?.defaultParts ?? 0).ToString(ic);
        }

        /// <summary>The once-per-scene line of a scene that draws no ghost splash (owner Q2).</summary>
        internal static string FormatGhostSplashSceneSkipLine(GhostSplashScene scene)
        {
            string reason = ResolveGhostSplashSceneGate(scene);
            return GhostSplashGateLinePrefix + "scene=" + scene + " reason=" + (reason ?? "none")
                + (reason == null ? "" : " (no ghost splash in this scene, owner default Q2a)");
        }

        /// <summary>
        /// Logs the scene skip once, from the scene addon's Start (which runs once per scene
        /// load), so the reason a ghost there never splashes is in the log.
        /// </summary>
        internal static void LogGhostSplashSceneSkip(GhostSplashScene scene)
        {
            if (ResolveGhostSplashSceneGate(scene) == null) return;
            ParsekLog.Info("SplashFx", FormatGhostSplashSceneSkipLine(scene));
        }

        #endregion
    }
}
