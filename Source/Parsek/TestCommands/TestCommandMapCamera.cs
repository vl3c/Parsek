using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>The parsed, validated <c>MapCamera</c> request.</summary>
    internal sealed class MapCameraRequest
    {
        /// <summary>The canonical body name the focus resolved to, or null when a ghost is the
        /// focus (<see cref="RecordingId"/>).</summary>
        internal string Focus;

        /// <summary>The recording whose ghost map vessel is the focus, or null for a body.</summary>
        internal string RecordingId;

        /// <summary>Which of that recording's live map vessels, when an overlapping loop flies
        /// several: the newest launch (default) or the oldest still flying.</summary>
        internal bool OldestCopy;

        /// <summary>Requested pitch in degrees (90 = straight down, 0 = edge-on), or null to keep
        /// the camera's current pitch.</summary>
        internal double? PitchDeg;

        /// <summary>Requested heading in degrees, or null to keep the current heading.</summary>
        internal double? HeadingDeg;

        /// <summary>Requested camera-to-focus distance in metres, or null to keep the current
        /// distance.</summary>
        internal double? DistanceMetres;

        /// <summary>Real seconds to hold the head AFTER the camera settled, before the OK
        /// (0 = answer on the settle frame).</summary>
        internal double HoldSeconds;
    }

    /// <summary>What one poll of an applied <c>MapCamera</c> concludes.</summary>
    internal enum MapCameraSettleOutcome
    {
        /// <summary>The camera is still moving to the new focus / distance.</summary>
        NotYet,

        /// <summary>The camera sits at the applied distance from its focus: terminal OK.</summary>
        Settled,

        /// <summary>The map closed or the scene left while settling: terminal ERROR.</summary>
        SceneLost,

        /// <summary>The budget expired before the camera settled: terminal ERROR.</summary>
        TimedOut,
    }

    /// <summary>What one poll of a settled <c>MapCamera</c>'s <c>hold=</c> concludes.</summary>
    internal enum MapCameraHoldOutcome
    {
        /// <summary>The hold has not run its real seconds yet.</summary>
        Holding,

        /// <summary>The hold ran out: terminal OK.</summary>
        Done,

        /// <summary>The map closed or the scene left during the hold: terminal ERROR.</summary>
        SceneLost,
    }

    /// <summary>
    /// Pure parse / validate / decision half of the ADDITIVE, automation-only
    /// <c>MapCamera (focus=&lt;body&gt; | recording=&lt;id&gt; [copy=oldest|newest]) [pitch=&lt;deg&gt;] [heading=&lt;deg&gt;]
    /// [distance=&lt;metres&gt;] [hold=&lt;seconds&gt;]</c> seam verb. The applier
    /// (<c>ParsekTestCommandAddon.MapCamera.cs</c>) drives stock's <c>PlanetariumCamera</c>
    /// (<c>SetTarget(MapObject)</c>, <c>camPitch</c> / <c>camHdg</c> in radians,
    /// <c>SetDistance</c> in scaled-space units) and reads back what the camera actually
    /// took. Contract: <c>docs/dev/design-map-geometry-dump.md</c>.
    ///
    /// <para><b>WHY IT EXISTS.</b> A map screenshot and a geometry dump are only comparable
    /// across runs when the camera is in the same place. The player sets the map camera by
    /// dragging; this verb sets it by value so a lane can frame a picture reproducibly.</para>
    ///
    /// <para><b>A GHOST AS THE FOCUS.</b> <c>recording=</c> focuses the ghost map vessel of a
    /// committed recording instead of a body, as a double click on its icon does. A looped
    /// mission that overlaps itself has one map vessel per launch still flying;
    /// <c>copy=</c> picks the oldest or the newest of them (lane FW-41, todo
    /// MAP-COPY-BOOKKEEPING). The choice is made once, at the apply: the camera then stays on
    /// that vessel until something else moves it.</para>
    ///
    /// <para><b>WHY IT IS TWO-PHASE.</b> Stock applies the request over several frames: the
    /// camera's <c>LateUpdate</c> clamps pitch to <c>[minPitch, maxPitch]</c> and the distance
    /// to the focus body's own minimum (two radii), and it LERPS the camera to the distance
    /// and SMOOTH-DAMPS the pivot to the new focus. An OK on the apply frame would report
    /// values the camera does not hold yet and let a following <c>CaptureScreenshot</c>
    /// photograph the transition. The head is held until the camera sits at its distance
    /// from the focus, and the reported values are the camera's own read-back.</para>
    ///
    /// <para><b>WHY <c>hold=</c>.</b> Stock fades every orbit line in and out by camera zoom
    /// (<c>OrbitRendererBase.SplineOpacityUpdate</c>: <c>lineOpacity</c> moves toward 1 or 0
    /// by <c>0.25 * Time.deltaTime</c> a frame, a full fade about 4 s at 1x), so a line the
    /// new framing shows is still fading in on the settle frame and one it hides is still
    /// fading out. <c>hold=</c> keeps the head that many REAL seconds after the settle, so a
    /// following <c>CaptureScreenshot</c> photographs the end state. It is wall-clock time:
    /// <c>Time.deltaTime</c> is scaled time, so under physics warp the fade runs faster per
    /// real second, at on-rails warp it runs at the 1x rate, and with the game paused
    /// (<c>timeScale</c> 0) it does not run at all and no hold finishes it. Game time moves
    /// during a hold at whatever rate the game runs.</para>
    ///
    /// <para>Values are validated against generous FIXED ranges (refused when outside); the
    /// camera's own limits then clamp, and a clamp is reported (<c>pitchClamped</c>,
    /// <c>distanceClamped</c>), never refused - the limits are stock's, they differ by body
    /// and install, and a lane that asks for 90 degrees and gets 89 still gets a usable
    /// picture.</para>
    /// </summary>
    internal static class TestCommandMapCamera
    {
        internal const string Verb = "MapCamera";

        internal const string FocusKey = "focus";
        internal const string PitchKey = "pitch";
        internal const string HeadingKey = "heading";
        internal const string DistanceKey = "distance";
        internal const string HoldKey = "hold";
        internal const string RecordingKey = "recording";
        internal const string CopyKey = "copy";

        internal const string CopyOldest = "oldest";
        internal const string CopyNewest = "newest";

        /// <summary>The cycle reported for a recording's one map vessel (no overlap copies).</summary>
        internal const long SingleGhostCycle = -1L;

        /// <summary>REJECTED: neither <c>focus=</c> nor <c>recording=</c>. One is required: a
        /// framing without its anchor is not reproducible.</summary>
        internal const string FocusArgMissingReason = "mapcamera-focus-arg-missing";

        /// <summary>REJECTED: <c>focus=</c> names no celestial body of this game.</summary>
        internal const string UnknownBodyReason = "mapcamera-unknown-body";

        /// <summary>REJECTED: <c>recording=</c> is blank, or stands beside <c>focus=</c>.</summary>
        internal const string RecordingInvalidReason = "mapcamera-recording-invalid";

        /// <summary>REJECTED: <c>copy=</c> is not <c>oldest</c> / <c>newest</c>, or stands without
        /// <c>recording=</c>.</summary>
        internal const string CopyInvalidReason = "mapcamera-copy-invalid";

        internal const string PitchInvalidReason = "mapcamera-pitch-invalid";
        internal const string PitchOutOfRangeReason = "mapcamera-pitch-out-of-range";
        internal const string HeadingInvalidReason = "mapcamera-heading-invalid";
        internal const string HeadingOutOfRangeReason = "mapcamera-heading-out-of-range";
        internal const string DistanceInvalidReason = "mapcamera-distance-invalid";
        internal const string DistanceOutOfRangeReason = "mapcamera-distance-out-of-range";
        internal const string HoldInvalidReason = "mapcamera-hold-invalid";
        internal const string HoldOutOfRangeReason = "mapcamera-hold-out-of-range";

        /// <summary>REJECTED: FLIGHT with the map closed (<c>DumpMapGeometry</c>'s token).</summary>
        internal const string MapViewClosedReason = TestCommandDumpMapGeometry.MapViewClosedReason;

        /// <summary>REJECTED: not a map scene (applier belt behind the dispatcher gate).</summary>
        internal const string NotMapSceneReason = TestCommandDumpMapGeometry.NotMapSceneReason;

        /// <summary>REJECTED: the recording has no ghost map vessel right now (an unknown id, no
        /// launch in flight, or a stretch the map draws no orbit for).</summary>
        internal const string NoGhostVesselReason = "mapcamera-no-ghost-vessel";

        /// <summary>ERROR: <c>PlanetariumCamera.fetch</c> is absent in a map scene.</summary>
        internal const string NoCameraReason = "mapcamera-no-camera";

        /// <summary>ERROR: the focus resolved but carries no <c>MapObject</c> to target.</summary>
        internal const string FocusNotTargetableReason = "mapcamera-focus-not-targetable";

        /// <summary>ERROR: stock did not take the focus (the camera's target after the apply is
        /// not the requested one).</summary>
        internal const string FocusNotAppliedReason = "mapcamera-focus-not-applied";

        /// <summary>ERROR: the map closed or the scene left while the camera settled.</summary>
        internal const string SceneLostReason = "mapcamera-scene-lost";

        /// <summary>ERROR: the budget ran out before the camera settled.</summary>
        internal const string NotSettledReason = "mapcamera-not-settled";

        /// <summary>The REJECTED vocabulary, in parse-then-admission order. hlib.MAPCAMERA_REASONS
        /// mirrors it (MapGeometrySeamVerbSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "mapcamera-focus-arg-missing",
            "mapcamera-unknown-body",
            "mapcamera-recording-invalid",
            "mapcamera-copy-invalid",
            "mapcamera-pitch-invalid",
            "mapcamera-pitch-out-of-range",
            "mapcamera-heading-invalid",
            "mapcamera-heading-out-of-range",
            "mapcamera-distance-invalid",
            "mapcamera-distance-out-of-range",
            "mapcamera-hold-invalid",
            "mapcamera-hold-out-of-range",
            "map-view-closed",
            "not-in-map-scene",
            "mapcamera-no-ghost-vessel",
        };

        /// <summary>The ERROR vocabulary (the verb reached stock's camera). hlib.MAPCAMERA_ERROR_REASONS
        /// mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "mapcamera-no-camera",
            "mapcamera-focus-not-targetable",
            "mapcamera-focus-not-applied",
            "mapcamera-scene-lost",
            "mapcamera-not-settled",
        };

        internal const double MinPitchDeg = -90.0;
        internal const double MaxPitchDeg = 90.0;
        internal const double MinHeadingDeg = -360.0;
        internal const double MaxHeadingDeg = 360.0;

        /// <summary>Upper bound on a requested distance (metres, about 67 AU). Far past any
        /// stock camera limit; a larger value is a typo, not a framing.</summary>
        internal const double MaxDistanceMetres = 1e13;

        /// <summary><c>hold=</c> range in real seconds, inclusive. 10 s is more than twice
        /// stock's full 0-to-1 fade at 1x (4 s) and leaves the settle at least 50 s of the
        /// verb's 60 s budget (<see cref="SettleBudgetSeconds"/>).</summary>
        internal const double MinHoldSeconds = 0.0;
        internal const double MaxHoldSeconds = 10.0;

        /// <summary>Relative tolerance of the settle test and of the clamp report.</summary>
        internal const double SettleRelativeTolerance = 1e-3;

        /// <summary>Absolute degree tolerance of the pitch / heading clamp report (the camera
        /// stores a float in radians, so a read-back differs from the request by float noise).</summary>
        internal const double AngleToleranceDeg = 1e-3;

        /// <summary>
        /// Resolves <paramref name="requested"/> against the game's body names: an exact
        /// match first, then a single case-insensitive one. Returns the canonical name or
        /// null.
        /// </summary>
        internal static string ResolveBody(string requested, IEnumerable<string> knownBodies)
        {
            if (string.IsNullOrEmpty(requested) || knownBodies == null)
                return null;
            string ci = null;
            int ciCount = 0;
            foreach (string name in knownBodies)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (string.Equals(name, requested, StringComparison.Ordinal))
                    return name;
                if (string.Equals(name, requested, StringComparison.OrdinalIgnoreCase))
                {
                    if (ci == null || !string.Equals(ci, name, StringComparison.Ordinal))
                        ciCount++;
                    ci = name;
                }
            }
            return ciCount == 1 ? ci : null;
        }

        /// <summary>
        /// Parses and validates the seven args. Exactly one of <c>focus</c> / <c>recording</c> is
        /// required, <c>copy</c> goes with <c>recording</c> only, and every other arg is optional
        /// (null keeps the camera's current value; an absent <c>hold</c> is 0). Returns false
        /// with the refusal reason; the first failing arg in the order focus, recording, copy,
        /// pitch, heading, distance, hold decides it. Whether the recording has a map vessel is
        /// the applier's live question (<see cref="NoGhostVesselReason"/>).
        /// </summary>
        internal static bool TryParse(
            string focusRaw, string recordingRaw, string copyRaw, string pitchRaw, string headingRaw, string distanceRaw,
            string holdRaw, IEnumerable<string> knownBodies,
            out MapCameraRequest request, out string rejectReason)
        {
            request = null;
            string focus = null;
            if (recordingRaw == null)
            {
                if (focusRaw == null || focusRaw.Trim().Length == 0)
                {
                    rejectReason = FocusArgMissingReason;
                    return false;
                }
                focus = ResolveBody(focusRaw.Trim(), knownBodies);
                if (focus == null)
                {
                    rejectReason = UnknownBodyReason;
                    return false;
                }
            }
            else if (focusRaw != null || recordingRaw.Trim().Length == 0)
            {
                rejectReason = RecordingInvalidReason;
                return false;
            }
            if (copyRaw != null
                && (recordingRaw == null || (copyRaw != CopyOldest && copyRaw != CopyNewest)))
            {
                rejectReason = CopyInvalidReason;
                return false;
            }

            if (!TryParseOptional(pitchRaw, MinPitchDeg, MaxPitchDeg, false,
                    PitchInvalidReason, PitchOutOfRangeReason, out double? pitch, out rejectReason))
                return false;
            if (!TryParseOptional(headingRaw, MinHeadingDeg, MaxHeadingDeg, false,
                    HeadingInvalidReason, HeadingOutOfRangeReason, out double? heading, out rejectReason))
                return false;
            if (!TryParseOptional(distanceRaw, 0.0, MaxDistanceMetres, true,
                    DistanceInvalidReason, DistanceOutOfRangeReason, out double? distance, out rejectReason))
                return false;
            if (!TryParseOptional(holdRaw, MinHoldSeconds, MaxHoldSeconds, false,
                    HoldInvalidReason, HoldOutOfRangeReason, out double? hold, out rejectReason))
                return false;

            request = new MapCameraRequest
            {
                Focus = focus,
                RecordingId = recordingRaw?.Trim(),
                OldestCopy = copyRaw == CopyOldest,
                PitchDeg = pitch,
                HeadingDeg = heading,
                DistanceMetres = distance,
                HoldSeconds = hold ?? 0.0,
            };
            rejectReason = null;
            return true;
        }

        /// <summary>
        /// The launch cycle to focus among a recording's live map vessels: the lowest for the
        /// oldest copy, the highest for the newest (<see cref="SingleGhostCycle"/> stands for the
        /// recording's one vessel, which is older than any copy beside it). False when none flies.
        /// </summary>
        internal static bool TryPickCopy(IEnumerable<long> liveCycles, bool oldest, out long cycle)
        {
            cycle = 0L;
            bool found = false;
            if (liveCycles == null)
                return false;
            foreach (long c in liveCycles)
            {
                if (!found || (oldest ? c < cycle : c > cycle))
                    cycle = c;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// Parses one optional invariant-culture number into <c>[min, max]</c> (or
        /// <c>(min, max]</c> when <paramref name="minExclusive"/>). An absent arg is valid and
        /// yields null; an unparsable or non-finite one is <paramref name="invalidReason"/>; a
        /// finite one outside the range is <paramref name="rangeReason"/>.
        /// </summary>
        internal static bool TryParseOptional(
            string raw, double min, double max, bool minExclusive,
            string invalidReason, string rangeReason,
            out double? value, out string rejectReason)
        {
            value = null;
            rejectReason = null;
            if (raw == null)
                return true;
            if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v))
            {
                rejectReason = invalidReason;
                return false;
            }
            bool belowMin = minExclusive ? v <= min : v < min;
            if (belowMin || v > max)
            {
                rejectReason = rangeReason;
                return false;
            }
            value = v;
            return true;
        }

        /// <summary>Degrees to the radians stock's <c>camPitch</c> / <c>camHdg</c> hold.</summary>
        internal static float DegToRad(double deg) => (float)(deg * Math.PI / 180.0);

        /// <summary>Radians (stock's camera fields) to degrees.</summary>
        internal static double RadToDeg(float rad) => rad * 180.0 / Math.PI;

        /// <summary>Metres to the scaled-space units <c>PlanetariumCamera.SetDistance</c> takes.</summary>
        internal static float MetresToScaled(double metres, double scaleFactor)
            => scaleFactor > 0.0 ? (float)(metres / scaleFactor) : 0f;

        /// <summary>
        /// Whether an applied angle differs from its request by more than float noise. False
        /// when nothing was requested.
        /// </summary>
        internal static bool AngleClamped(double? requestedDeg, double appliedDeg)
            => requestedDeg.HasValue && Math.Abs(appliedDeg - requestedDeg.Value) > AngleToleranceDeg;

        /// <summary>
        /// Whether an applied distance differs from its request by more than the relative
        /// tolerance (stock clamped it). False when nothing was requested.
        /// </summary>
        internal static bool DistanceClamped(double? requestedMetres, double appliedMetres)
        {
            if (!requestedMetres.HasValue)
                return false;
            double req = requestedMetres.Value;
            return Math.Abs(appliedMetres - req) > SettleRelativeTolerance * Math.Max(Math.Abs(req), 1.0);
        }

        /// <summary>Consecutive polls the camera must hold still (relative to its focus) to count
        /// as settled when its world distance cannot be compared with the distance it holds.</summary>
        internal const int StableFramesRequired = 3;

        /// <summary>
        /// One settle poll. The camera is settled, at least one frame after the apply (so the
        /// camera's <c>LateUpdate</c> clamps have run), when its actual distance from the focus
        /// matches the distance it holds within <see cref="SettleRelativeTolerance"/>, OR when
        /// its position relative to the focus has held still for
        /// <see cref="StableFramesRequired"/> polls (the backstop for a focus transform whose
        /// scale makes the two distances incomparable). A lost scene is decided first and a
        /// settled camera before the budget.
        /// </summary>
        internal static MapCameraSettleOutcome DecideSettle(
            bool sceneStillMap, int framesSinceApply, double actualDistanceScaled,
            double heldDistanceScaled, int stableFrames, bool budgetExpired)
        {
            if (!sceneStillMap)
                return MapCameraSettleOutcome.SceneLost;
            if (framesSinceApply >= 1
                && (IsAtDistance(actualDistanceScaled, heldDistanceScaled)
                    || stableFrames >= StableFramesRequired))
                return MapCameraSettleOutcome.Settled;
            if (budgetExpired)
                return MapCameraSettleOutcome.TimedOut;
            return MapCameraSettleOutcome.NotYet;
        }

        /// <summary>
        /// Whether the camera moved by no more than a tenth of the settle tolerance between two
        /// polls (<paramref name="moved"/> in scaled units against the held distance).
        /// </summary>
        internal static bool IsStill(double moved, double held)
        {
            if (double.IsNaN(moved) || double.IsInfinity(moved)
                || double.IsNaN(held) || double.IsInfinity(held) || held <= 0.0)
                return false;
            return moved <= 0.1 * SettleRelativeTolerance * held;
        }

        /// <summary>
        /// The part of the verb's budget the SETTLE may use: the budget minus the hold, so a
        /// settle plus its hold never runs past the budget the harness sizes the step by. Never
        /// negative.
        /// </summary>
        internal static double SettleBudgetSeconds(double stepBudgetSeconds, double holdSeconds)
        {
            double hold = holdSeconds > 0.0 ? holdSeconds : 0.0;
            double left = stepBudgetSeconds - hold;
            return left > 0.0 ? left : 0.0;
        }

        /// <summary>
        /// One poll of the post-settle hold. A lost scene is decided first; the hold is done
        /// once <paramref name="elapsedRealSeconds"/> (wall clock since the settle) reaches
        /// <paramref name="holdSeconds"/>. A non-finite elapsed time holds on (the wall clock
        /// is the poll's own, so it cannot stay non-finite).
        /// </summary>
        internal static MapCameraHoldOutcome DecideHold(
            bool sceneStillMap, double elapsedRealSeconds, double holdSeconds)
        {
            if (!sceneStillMap)
                return MapCameraHoldOutcome.SceneLost;
            if (double.IsNaN(elapsedRealSeconds) || double.IsInfinity(elapsedRealSeconds))
                return MapCameraHoldOutcome.Holding;
            return elapsedRealSeconds >= holdSeconds
                ? MapCameraHoldOutcome.Done
                : MapCameraHoldOutcome.Holding;
        }

        internal static bool IsAtDistance(double actual, double held)
        {
            if (double.IsNaN(actual) || double.IsInfinity(actual)
                || double.IsNaN(held) || double.IsInfinity(held) || held <= 0.0)
                return false;
            return Math.Abs(actual - held) <= SettleRelativeTolerance * held;
        }

        /// <summary>The log subsystem tag the seam writes under.</summary>
        internal const string LogTag = "TestCommands";

        /// <summary>
        /// Logs a settled camera: the values it holds, what was clamped, and the stock pitch
        /// limits a clamp came from.
        /// </summary>
        internal static void LogSettled(
            string focus, double pitchDeg, double headingDeg, double distanceMetres,
            bool pitchClamped, bool distanceClamped, double minPitchDeg, double maxPitchDeg, int frames,
            double holdSeconds)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(LogTag, "mapcamera ok focus=" + (focus ?? string.Empty)
                + " pitch=" + pitchDeg.ToString("R", ic)
                + " heading=" + headingDeg.ToString("R", ic)
                + " distance=" + distanceMetres.ToString("R", ic)
                + " pitchClamped=" + (pitchClamped ? "true" : "false")
                + " distanceClamped=" + (distanceClamped ? "true" : "false")
                + " minPitch=" + minPitchDeg.ToString("R", ic)
                + " maxPitch=" + maxPitchDeg.ToString("R", ic)
                + " frames=" + frames.ToString(ic)
                + " hold=" + holdSeconds.ToString("R", ic));
        }

        /// <summary>Logs which ghost map vessel <c>recording=</c> resolved to, before the camera
        /// is moved onto it.</summary>
        internal static void LogGhostFocus(
            string recordingId, bool oldest, long cycle, uint pid, int copies, string vesselName)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(LogTag, "mapcamera ghost focus recording=" + (recordingId ?? string.Empty)
                + " copy=" + (oldest ? CopyOldest : CopyNewest)
                + " cycle=" + cycle.ToString(ic)
                + " pid=" + pid.ToString(ic)
                + " copies=" + copies.ToString(ic)
                + " vessel='" + (vesselName ?? string.Empty) + "'");
        }

        /// <summary>Logs a settled camera that now holds for <c>hold=</c> real seconds before
        /// its OK.</summary>
        internal static void LogHolding(string focus, double holdSeconds, int frames)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(LogTag, "mapcamera settled, holding focus=" + (focus ?? string.Empty)
                + " hold=" + holdSeconds.ToString("R", ic)
                + " frames=" + frames.ToString(ic));
        }

        /// <summary>The OK payload: the values the camera actually holds, what was clamped,
        /// and the real seconds it held after settling.</summary>
        internal static List<KeyValuePair<string, string>> BuildPayload(
            string focus, double pitchDeg, double headingDeg, double distanceMetres,
            bool pitchClamped, bool distanceClamped, int frames, double holdSeconds)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("focus", focus ?? string.Empty),
                new KeyValuePair<string, string>("pitch", pitchDeg.ToString("R", ic)),
                new KeyValuePair<string, string>("heading", headingDeg.ToString("R", ic)),
                new KeyValuePair<string, string>("distance", distanceMetres.ToString("R", ic)),
                new KeyValuePair<string, string>("pitchClamped", pitchClamped ? "true" : "false"),
                new KeyValuePair<string, string>("distanceClamped", distanceClamped ? "true" : "false"),
                new KeyValuePair<string, string>("frames", frames.ToString(ic)),
                new KeyValuePair<string, string>("hold", holdSeconds.ToString("R", ic)),
            };
        }
    }
}
