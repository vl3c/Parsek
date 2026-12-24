using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>The stock player actions <c>EvaGroundScience</c> drives.</summary>
    internal enum EvaGroundScienceAction
    {
        /// <summary>Place a ground-deployable part from the EVA kerbal's inventory.</summary>
        Place,

        /// <summary>Pick a deployed ground part back up into the kerbal's inventory.</summary>
        Pickup,

        /// <summary>Move a stored part from a nearby vessel's inventory container into the
        /// EVA kerbal's inventory: the inventory window drag a player makes to carry the
        /// next part of a multi-part cluster (one Breaking Ground part fills most of a
        /// kerbal's 40 L).</summary>
        Take,

        /// <summary>Move the EVA kerbal onto the ground at a set horizontal distance from an
        /// anchor vessel, along his current bearing from it or along an explicit compass
        /// <c>bearing=</c>: the steps a player walks between a container and the spot a
        /// part goes. Driven as a short teleport to the terrain (see the applier). A step
        /// during a live recording leaves a jump in the kerbal's trajectory, which the
        /// ghost replays as a fast slide; nothing reads it as a defect.</summary>
        Step,

        /// <summary>EVA construction: take a part out of the kerbal's own inventory and attach
        /// it to a named node of a nearby vessel's part, through stock's construction mode
        /// (see <c>TestCommandEvaConstruction</c>).</summary>
        Attach,

        /// <summary>EVA construction: take a named part off a nearby vessel and store it in an
        /// empty slot of the kerbal's own inventory, through stock's construction mode.</summary>
        Detach,

        /// <summary>EVA construction, the held-part click: holding a part taken from the kerbal's
        /// own inventory, click a named part of a nearby loose (Debris / DroppedPart) vessel;
        /// stock drops the held part and picks the clicked one up, removing its whole vessel
        /// (see <c>TestCommandEvaConstructionSwap</c>). The picked part is then stored in an
        /// empty slot.</summary>
        Swap,
    }

    /// <summary>One stored part a take could come from: a container slot on a loaded
    /// vessel, with the kerbal's distance to that container's part.</summary>
    internal struct GroundTakeCandidate
    {
        public int ContainerIndex;
        public int Slot;
        public string PartName;
        public double DistanceMeters;
    }

    /// <summary>The pure take-source verdict.</summary>
    internal enum GroundTakeSourceDecision
    {
        /// <summary><see cref="GroundTakeSourceChoice.Candidate"/> names the source.</summary>
        Found,

        /// <summary>No loaded container stores the part.</summary>
        NotStored,

        /// <summary>A container stores it, but none within stock's EVA inventory reach.</summary>
        OutOfRange,
    }

    internal struct GroundTakeSourceChoice
    {
        public GroundTakeSourceDecision Decision;
        public GroundTakeCandidate Candidate;

        /// <summary>The nearest container holding the part, in range or not (for the
        /// out-of-range refusal line); <see cref="double.MaxValue"/> when none.</summary>
        public double NearestDistanceMeters;
    }

    /// <summary>Per-poll decision while the placement preview is live.</summary>
    internal enum GroundPlaceConfirmDecision
    {
        /// <summary>The preview is still being built, or a press is in flight: poll again.</summary>
        Wait,

        /// <summary>The preview is built and stock reads the spot as placeable: press the
        /// EVA jump key (stock's placement-confirm binding) on the next frame.</summary>
        Press,

        /// <summary>Every allowed press was spent and the preview is still up.</summary>
        GiveUp,
    }

    /// <summary>The two-phase completion outcome, shared by both actions.</summary>
    internal enum GroundScienceCompletionDecision
    {
        StillWaiting,
        CompleteOk,
        Timeout,
    }

    /// <summary>
    /// Pure decision core for the <c>EvaGroundScience</c> seam verb (coverage wave 10, the
    /// D7 <c>inventory-place-remove</c> cell). The Unity applier is
    /// <c>ParsekTestCommandAddon.EvaGroundScience.cs</c>.
    ///
    /// <para>WHAT IT DRIVES, decompiled from KSP 1.12.5 Assembly-CSharp. PLACE is the
    /// inventory PAW slot click (<c>UIPartActionInventory.StartPartPlacement</c> calls
    /// the public <c>ModuleInventoryPart.DeployInventoryItem(slot)</c>, which builds the
    /// placement preview) followed by the confirm key: <c>ModuleInventoryPart.OnUpdate</c>
    /// places the part only when <c>GameSettings.EVA_Jump.GetKeyDown()</c> reads true with
    /// the preview on terrain, inside the ground-offset cap and collision-free. The
    /// applier presses that key for exactly one frame through a Harmony prefix on
    /// <c>KeyBinding.GetKeyDown</c> scoped to the <c>EVA_Jump</c> instance (installed
    /// for the press and removed straight after), which still honours the binding's input
    /// lock. Everything after the key - <c>DeployGroundPart</c> -> <c>AddVessel</c> -> the
    /// new vessel's <c>ModuleGroundSciencePart.OnStart</c> firing
    /// <c>GameEvents.onGroundSciencePartDeployed</c> - is stock's own code; the seam fires
    /// no GameEvent. PICKUP is the part's PAW "Pick Up" button, the
    /// <c>ModuleGroundPart.RetrievePart</c> KSPEvent, invoked through its own
    /// <c>BaseEvent</c>; stock fires <c>onGroundSciencePartRemoved</c> from inside it.</para>
    /// </summary>
    internal static class TestCommandEvaGroundScience
    {
        internal const string ActionArg = "action";
        internal const string PartArg = "part";
        internal const string PlaceToken = "place";
        internal const string PickupToken = "pickup";
        internal const string TakeToken = "take";
        internal const string StepToken = "step";
        internal const string AttachToken = "attach";
        internal const string DetachToken = "detach";
        internal const string SwapToken = "swap";

        /// <summary>Step only: the anchor vessel's persistentId.</summary>
        internal const string AnchorArg = "anchor";

        /// <summary>Step only: the horizontal distance, in metres, from the anchor.</summary>
        internal const string DistanceArg = "distance";

        /// <summary>Step only, optional: the compass bearing, in degrees clockwise from the
        /// anchor's local north in [0, 360), of the spot from the anchor. Absent, the kerbal
        /// moves along his own current bearing from the anchor.</summary>
        internal const string BearingArg = "bearing";

        /// <summary>Upper bound on a step: a short walk off a lander, never a relocation. Past the
        /// 30 m under which a flight reads as idle on the pad and the 50 m launch-site circle, so a
        /// kerbal set down off his ship keeps the flight (lanes KKS-1, KSW-1).</summary>
        internal const double MaxStepDistanceMeters = 100.0;

        /// <summary>Height above the PQS terrain the kerbal is set down at; he settles by
        /// gravity from there (PQS height ignores surface colliders by a few centimetres).</summary>
        internal const double StepLiftMeters = 0.5;

        /// <summary>How far, horizontally, the settled kerbal may stand from the step's
        /// target spot (a landing kerbal slides a little).</summary>
        internal const double StepToleranceMeters = 1.5;

        /// <summary>
        /// Physics frames stock's <c>CollisionEnhancer</c> on each of the kerbal's parts is
        /// told to skip around a step move (its public <c>framesToSkip</c>). Decompiled
        /// KSP 1.12.5: every <c>FixedUpdate</c> in which a part moved more than ~0.1 m since
        /// the last one, it linecasts from the old position to the new one against the
        /// terrain layer and, on a hit, puts the part back at the hit point
        /// (<c>TRANSLATE_BACK</c>, the anti-tunnelling guard). A kerbal standing on the
        /// ground starts that segment at the terrain, so every teleport from a standing
        /// kerbal was translated straight back (EVA-8 `2026-09-29_1618`). A skipped frame
        /// just re-reads the part's position, so the move is not seen as a sweep.
        /// </summary>
        internal const int StepCollisionSkipFrames = 5;

        /// <summary>Height of the kerbal's lowest collider point above the ground collider
        /// the step sets him down at (so he lands in a frame or two instead of dropping).</summary>
        internal const double StepSetDownMarginMeters = 0.05;

        /// <summary>Margin kept above the crash guard (see <see cref="StepSetDownAltitude"/>).</summary>
        internal const double StepCrashGuardMarginMeters = 0.05;

        /// <summary>How far the settled kerbal's lowest collider point may sit from the ground
        /// collider under him (either side) for the step to count as done.</summary>
        internal const double StepGroundClearanceToleranceMeters = 0.25;

        /// <summary>Largest believable distance from the kerbal's origin down to his lowest
        /// collider point; a measurement outside [0, this] is ignored.</summary>
        internal const double MaxFeetDepthMeters = 2.5;

        /// <summary>The ground a step used for the set-down.</summary>
        internal const string GroundSourceRaycast = "raycast";
        internal const string GroundSourcePqs = "pqs";

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>
        /// The altitude to set the kerbal's ORIGIN down at so his feet land on the ground.
        /// <para><paramref name="groundAltitude"/> is the altitude of the ground COLLIDER at the
        /// target (a raycast onto layer 15, the collider the placement preview lands on); NaN
        /// when the ray missed, which falls back to the analytic PQS height
        /// <paramref name="pqsTerrain"/>. The PQS height is not the ground a kerbal stands on:
        /// in EVA-9 `2026-09-29_1931` the step set Jeb down 0.53 m over PQS 151.36 and he ended
        /// half under the ground, while a set-down 1.93 m over PQS 150.42 ragdolled him.
        /// <paramref name="feetDepth"/> is how far below his origin his lowest collider point
        /// is, measured before the move; the origin goes that far plus
        /// <see cref="StepSetDownMarginMeters"/> above the ground. An unbelievable depth falls
        /// back to <see cref="StepLiftMeters"/>.</para>
        /// <para>CRASH GUARD: a vessel that is not landed is destroyed once its altitude reads
        /// below its terrain altitude (decompiled <c>Vessel</c>, KSP 1.12.5; EVA-8
        /// `2026-09-29_1729`), so the origin is never set below the target's PQS height or the
        /// vessel's cached <c>terrainAltitude</c> (stock's -1 "unknown" ignored) plus
        /// <see cref="StepCrashGuardMarginMeters"/>.</para>
        /// </summary>
        internal static double StepSetDownAltitude(double groundAltitude, double pqsTerrain,
            double feetDepth, double cachedTerrain, out string groundSource, out bool guarded)
        {
            bool groundKnown = IsFinite(groundAltitude);
            groundSource = groundKnown ? GroundSourceRaycast : GroundSourcePqs;
            double baseAlt = groundKnown ? groundAltitude : pqsTerrain;
            bool depthKnown = IsFinite(feetDepth) && feetDepth >= 0.0 && feetDepth <= MaxFeetDepthMeters;
            double alt = baseAlt + (depthKnown ? feetDepth + StepSetDownMarginMeters : StepLiftMeters);
            double guard = double.NegativeInfinity;
            if (IsFinite(pqsTerrain)) guard = pqsTerrain;
            if (IsFinite(cachedTerrain) && cachedTerrain != -1.0 && cachedTerrain > guard)
                guard = cachedTerrain;
            guarded = false;
            if (!double.IsNegativeInfinity(guard) && alt < guard + StepCrashGuardMarginMeters)
            {
                alt = guard + StepCrashGuardMarginMeters;
                guarded = true;
            }
            return alt;
        }

        /// <summary>Is the settled kerbal's lowest collider point within
        /// <see cref="StepGroundClearanceToleranceMeters"/> of the ground collider under him?
        /// An unmeasured clearance (NaN) is not.</summary>
        internal static bool IsGroundClearanceOk(double feetClearance)
            => IsFinite(feetClearance) && Math.Abs(feetClearance) <= StepGroundClearanceToleranceMeters;

        /// <summary>The grep-stable per-step ground line: where the settled kerbal's feet are
        /// relative to the ground collider under him.</summary>
        internal static string FormatStepGroundLine(string kerbalName, double feetClearance,
            double originClearance, string groundSource, bool ok)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "evagroundscience step ground kerbal=" + (kerbalName ?? string.Empty)
                + " feetClearance=" + (IsFinite(feetClearance) ? feetClearance.ToString("F2", ic) : "nan")
                + " originClearance=" + (IsFinite(originClearance) ? originClearance.ToString("F2", ic) : "nan")
                + " tolerance=" + StepGroundClearanceToleranceMeters.ToString("F2", ic)
                + " groundSource=" + (groundSource ?? "?")
                + " ok=" + (ok ? "true" : "false");
        }

        /// <summary>Stock's <c>KerbalEVA.recoverThreshold</c>: a ragdolled kerbal may get up
        /// only below this speed (m/s).</summary>
        internal const double RagdollRecoverMaxSpeed = 0.6;

        /// <summary>Seconds a kerbal lies in the ragdoll state before the step gets him up
        /// (stock's own recover check waits 0.2 s).</summary>
        internal const double RagdollRecoverAfterSeconds = 0.5;

        /// <summary>Get-ups one step may trigger.</summary>
        internal const int MaxRagdollRecovers = 3;

        /// <summary>
        /// Should the step get a ragdolled kerbal back on his feet? Decompiled
        /// <c>KerbalEVA.CanRecover</c> (KSP 1.12.5): the ACTIVE kerbal leaves the ragdoll state
        /// only once the player gives a movement input (<c>tgtRpos != 0</c>), so a kerbal who
        /// stumbled on landing (a set-down more than ~0.6 m above the ground lands faster than
        /// <c>stumbleThreshold</c> 3.5 m/s) lies there for good in an unattended run (EVA-8
        /// `2026-09-29_1759`: the Go-ob place waited 120 s on `standing=false`). The seam runs
        /// stock's own <c>On_recover_start</c> event instead, the transition that input
        /// triggers, and only once he lies landed, slower than stock's recover threshold, for
        /// <see cref="RagdollRecoverAfterSeconds"/>, at most <see cref="MaxRagdollRecovers"/>
        /// times.
        /// </summary>
        internal static bool ShouldRecoverFromRagdoll(bool isRagdoll, bool inRagdollState, bool landed,
            double speed, double secondsInState, int recoversSoFar)
        {
            if (!isRagdoll || !inRagdollState || !landed) return false;
            if (recoversSoFar >= MaxRagdollRecovers) return false;
            if (double.IsNaN(speed) || speed >= RagdollRecoverMaxSpeed) return false;
            return secondsInState >= RagdollRecoverAfterSeconds;
        }

        /// <summary>The move method a step's log line names, so a lane can prove which ran:
        /// KerbalEVA's ground anchor released, then the transforms and every rigidbody pose
        /// written together.</summary>
        internal const string StepMoveMethod = "anchor-release+rb-pose";

        /// <summary>
        /// The per-move log line. The prefix up to <c>skipFrames=</c> is the shape the cluster
        /// lanes already pin; <c>method=</c> and the anchor fields follow it.
        /// </summary>
        internal static string FormatStepMoveLine(string kerbalName, int move, int collisionEnhancers,
            bool evaModuleFound, bool wasAnchored, bool anchorReleased, int rigidbodiesPosed,
            double targetTerrain = double.NaN, double setDownAltitude = double.NaN,
            double groundAltitude = double.NaN, double feetDepth = double.NaN,
            string groundSource = null, bool guarded = false)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "evagroundscience step move kerbal=" + (kerbalName ?? string.Empty)
                + " move=" + move.ToString(ic)
                + " collisionEnhancersSkipped=" + collisionEnhancers.ToString(ic)
                + " skipFrames=" + StepCollisionSkipFrames.ToString(ic)
                + " method=" + StepMoveMethod
                + " evaModule=" + (evaModuleFound ? "true" : "false")
                + " wasAnchored=" + (wasAnchored ? "true" : "false")
                + " anchorReleased=" + (anchorReleased ? "true" : "false")
                + " rigidbodiesPosed=" + rigidbodiesPosed.ToString(ic)
                + " terrain=" + (double.IsNaN(targetTerrain) ? "?" : targetTerrain.ToString("F2", ic))
                + " setDownAlt=" + (double.IsNaN(setDownAltitude) ? "?" : setDownAltitude.ToString("F2", ic))
                + " groundAlt=" + (double.IsNaN(groundAltitude) ? "?" : groundAltitude.ToString("F2", ic))
                + " feetDepth=" + (double.IsNaN(feetDepth) ? "?" : feetDepth.ToString("F2", ic))
                + " groundSource=" + (groundSource ?? "?")
                + " crashGuard=" + (guarded ? "true" : "false");
        }

        /// <summary>Frames after a move before a kerbal still off target gets the move
        /// again (the move's own settle).</summary>
        internal const int StepReapplyFrames = 20;

        /// <summary>Moves one step may make before it waits out its budget.</summary>
        internal const int MaxStepMoves = 3;

        /// <summary>
        /// Should the step move the kerbal again? Only while he is still more than
        /// <see cref="StepToleranceMeters"/> (horizontal) from the target, only once the last
        /// move had <see cref="StepReapplyFrames"/> frames to land, and at most
        /// <see cref="MaxStepMoves"/> moves in all.
        /// </summary>
        internal static bool ShouldReapplyStep(double offTargetMeters, int framesSinceMove, int movesSoFar)
            => ShouldReapplyStep(offTargetMeters, false, framesSinceMove, movesSoFar);

        /// <summary>As above, also moving again a kerbal who landed on the spot but with his
        /// feet off the ground collider (<paramref name="landedGroundOff"/>: landed and the
        /// clearance outside tolerance), e.g. set down partly inside the ground.</summary>
        internal static bool ShouldReapplyStep(double offTargetMeters, bool landedGroundOff,
            int framesSinceMove, int movesSoFar)
        {
            if (movesSoFar >= MaxStepMoves) return false;
            if (framesSinceMove < StepReapplyFrames) return false;
            return double.IsNaN(offTargetMeters) || offTargetMeters > StepToleranceMeters || landedGroundOff;
        }

        /// <summary>Optional <c>faceAway=true</c> on place: turn the kerbal away from the
        /// nearest other loaded vessel first (a kerbal just off a ladder faces the hull, and
        /// stock puts the preview straight ahead of it).</summary>
        internal const string FaceAwayArg = "faceAway";

        /// <summary>Presses allowed before the confirm phase gives up. Stock answers an
        /// invalid spot with its "not allowed" sound and leaves the preview up, so one
        /// press is not always the last word. Sized to leave one press per face-away
        /// re-turn (<see cref="MaxReTurns"/>).</summary>
        internal const int MaxConfirmPresses = 8;

        /// <summary>Frames to wait after a press before reading its effect (the press
        /// frame itself, then the frame stock's placement runs in).</summary>
        internal const int FramesBetweenPresses = 10;

        /// <summary>Frames the new or removed vessel must stay in its final state before
        /// OK, so the recorder's own line lands before the next step.</summary>
        internal const int SettleFrames = 30;

        internal static bool TryParseAction(string raw, out EvaGroundScienceAction action)
        {
            action = EvaGroundScienceAction.Place;
            if (raw == PlaceToken) return true;
            if (raw == PickupToken)
            {
                action = EvaGroundScienceAction.Pickup;
                return true;
            }
            if (raw == TakeToken)
            {
                action = EvaGroundScienceAction.Take;
                return true;
            }
            if (raw == StepToken)
            {
                action = EvaGroundScienceAction.Step;
                return true;
            }
            if (raw == AttachToken)
            {
                action = EvaGroundScienceAction.Attach;
                return true;
            }
            if (raw == DetachToken)
            {
                action = EvaGroundScienceAction.Detach;
                return true;
            }
            if (raw == SwapToken)
            {
                action = EvaGroundScienceAction.Swap;
                return true;
            }
            return false;
        }

        /// <summary>Parses the step's <c>anchor=</c> (a non-zero uint pid) and
        /// <c>distance=</c> (InvariantCulture, finite, in (0, <see cref="MaxStepDistanceMeters"/>]).
        /// Returns false with the refusal reason in <paramref name="error"/>.</summary>
        internal static bool TryParseStepArgs(string anchorRaw, string distanceRaw,
            out uint anchorPid, out double distance, out string error)
        {
            anchorPid = 0;
            distance = 0;
            error = null;
            if (string.IsNullOrEmpty(anchorRaw)
                || !uint.TryParse(anchorRaw, NumberStyles.None, CultureInfo.InvariantCulture, out anchorPid)
                || anchorPid == 0)
            {
                error = "step-anchor-invalid";
                return false;
            }
            if (string.IsNullOrEmpty(distanceRaw)
                || !double.TryParse(distanceRaw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out distance)
                || double.IsNaN(distance) || double.IsInfinity(distance)
                || distance <= 0 || distance > MaxStepDistanceMeters)
            {
                error = "step-distance-invalid";
                distance = 0;
                return false;
            }
            return true;
        }

        /// <summary>Optional <c>holdSeconds=</c> on place: keep the preview up this long (real
        /// time, from when it first shows) before the first confirm press, so the kerbal visibly
        /// holds the part (design: docs/parsek-flight-recorder-design.md section 4.14).</summary>
        internal const string HoldSecondsArg = "holdSeconds";

        /// <summary>The longest hold a place step may ask for; the verb's whole budget is 60 s.</summary>
        internal const double MaxHoldSeconds = 20.0;

        /// <summary>Parses <c>holdSeconds=</c>: absent is 0; otherwise InvariantCulture, finite, in
        /// [0, <see cref="MaxHoldSeconds"/>]. Returns false with <c>hold-seconds-invalid</c>.</summary>
        internal static bool TryParseHoldSeconds(string raw, out double holdSeconds, out string error)
        {
            holdSeconds = 0;
            error = null;
            if (string.IsNullOrEmpty(raw)) return true;
            if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double h)
                || double.IsNaN(h) || double.IsInfinity(h) || h < 0 || h > MaxHoldSeconds)
            {
                error = "hold-seconds-invalid";
                return false;
            }
            holdSeconds = h;
            return true;
        }

        /// <summary>Is the place step still holding the preview before its first press?</summary>
        internal static bool ShouldHoldPreview(double holdSeconds, int pressesSoFar, double secondsSincePreviewUp)
        {
            return holdSeconds > 0 && pressesSoFar == 0
                && secondsSincePreviewUp < holdSeconds;
        }

        /// <summary>Optional <c>then=</c> on place: <c>place</c> (the default) presses the confirm
        /// key; <c>hold</c> ends the step with the part still in the kerbal's hand.</summary>
        internal const string PlaceThenArg = "then";

        /// <summary>Parses <see cref="PlaceThenArg"/>: absent, empty or <c>place</c> is false,
        /// <c>hold</c> is true, anything else returns false with <c>place-then-unknown</c>. Case is
        /// ignored, as on the detach's own <c>then=</c>.</summary>
        internal static bool TryParsePlaceThen(string raw, out bool endHeld, out string error)
        {
            endHeld = false;
            error = null;
            if (string.IsNullOrEmpty(raw) || string.Equals(raw, "place", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(raw, "hold", StringComparison.OrdinalIgnoreCase))
            {
                endHeld = true;
                return true;
            }
            error = "place-then-unknown";
            return false;
        }

        /// <summary>The line a <c>then=hold</c> place writes when it ends with the part in the
        /// hand.</summary>
        internal static string FormatPlaceHeld(string part, int slot, double heldSeconds, string inventory)
        {
            return "evagroundscience place held part=" + part
                + " slot=" + slot.ToString(CultureInfo.InvariantCulture)
                + " heldSeconds=" + heldSeconds.ToString("F2", CultureInfo.InvariantCulture)
                + " inventory=" + inventory;
        }

        /// <summary>Parses the step's optional <c>bearing=</c>: absent or empty means no
        /// bearing (<paramref name="hasBearing"/> false, success). Present, it must be an
        /// unsigned InvariantCulture decimal in [0, 360); otherwise false with
        /// <c>step-bearing-invalid</c>.</summary>
        internal static bool TryParseStepBearing(string raw, out bool hasBearing,
            out double bearingDegrees, out string error)
        {
            hasBearing = false;
            bearingDegrees = 0;
            error = null;
            if (string.IsNullOrEmpty(raw)) return true;
            if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                    out double b)
                || double.IsNaN(b) || double.IsInfinity(b) || b < 0 || b >= 360.0)
            {
                error = "step-bearing-invalid";
                return false;
            }
            hasBearing = true;
            bearingDegrees = b;
            return true;
        }

        /// <summary>
        /// The latitude / longitude (degrees) of the point <paramref name="distance"/> metres
        /// from (<paramref name="latDeg"/>, <paramref name="lonDeg"/>) along compass bearing
        /// <paramref name="bearingDeg"/> (0 north, 90 east) on a sphere of
        /// <paramref name="radius"/>: the local tangent-plane offset, exact enough for the
        /// tens of metres a step covers. Longitude wraps into [-180, 180); the east offset's
        /// cos(latitude) is floored so a polar anchor cannot divide by zero.
        /// </summary>
        internal static void OffsetLatLonAlongBearing(double latDeg, double lonDeg,
            double bearingDeg, double distance, double radius, out double lat2, out double lon2)
        {
            double b = bearingDeg * Math.PI / 180.0;
            double north = Math.Cos(b) * distance;
            double east = Math.Sin(b) * distance;
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 1e-6);
            lat2 = latDeg + north / radius * 180.0 / Math.PI;
            lon2 = lonDeg + east / (radius * cosLat) * 180.0 / Math.PI;
            lon2 = ((lon2 + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        }

        /// <summary>
        /// The horizontal offset from the anchor to set the kerbal down at: his current
        /// horizontal offset (<paramref name="dx"/>, <paramref name="dz"/>, in any horizontal
        /// basis) rescaled to <paramref name="distance"/>, so he moves straight out along
        /// his own bearing. A kerbal directly above the anchor (no bearing) goes along
        /// (<paramref name="fallbackX"/>, <paramref name="fallbackZ"/>), or +x when that is
        /// degenerate too.
        /// </summary>
        internal static void StepHorizontalOffset(double dx, double dz, double distance,
            double fallbackX, double fallbackZ, out double ox, out double oz)
        {
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3)
            {
                dx = fallbackX;
                dz = fallbackZ;
                len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-6)
                {
                    dx = 1.0;
                    dz = 0.0;
                    len = 1.0;
                }
            }
            ox = dx / len * distance;
            oz = dz / len * distance;
        }

        /// <summary>A step completes once the kerbal is landed within
        /// <see cref="StepToleranceMeters"/> (horizontal) of the target spot itself, held for
        /// the settle window. The spot, not the distance from the anchor: a kerbal put back
        /// elsewhere at the right range must not pass. <paramref name="standing"/> is landed AND
        /// not ragdolled (a ragdolled kerbal is landed but cannot place).</summary>
        internal static GroundScienceCompletionDecision DecideStepCompletion(
            double elapsed, double budget, bool standing, double offTargetMeters, int settledFrames)
        {
            bool atTarget = !double.IsNaN(offTargetMeters) && offTargetMeters <= StepToleranceMeters;
            if (standing && atTarget && settledFrames >= SettleFrames)
                return GroundScienceCompletionDecision.CompleteOk;
            return elapsed >= budget
                ? GroundScienceCompletionDecision.Timeout
                : GroundScienceCompletionDecision.StillWaiting;
        }

        /// <summary>The wire token for an action (the inverse of <see cref="TryParseAction"/>).</summary>
        internal static string ActionToken(EvaGroundScienceAction action)
        {
            switch (action)
            {
                case EvaGroundScienceAction.Pickup: return PickupToken;
                case EvaGroundScienceAction.Take: return TakeToken;
                case EvaGroundScienceAction.Step: return StepToken;
                case EvaGroundScienceAction.Attach: return AttachToken;
                case EvaGroundScienceAction.Detach: return DetachToken;
                case EvaGroundScienceAction.Swap: return SwapToken;
                default: return PlaceToken;
            }
        }

        /// <summary>Take only, optional: the name of another kerbal on EVA whose personal
        /// inventory is the take's ONLY source (the inventory window a player opens on a
        /// second kerbal standing next to him). Absent, a take reads the containers of the
        /// loaded vessels that are not kerbals, as before.</summary>
        internal const string FromArg = "from";

        /// <summary>
        /// Is <paramref name="vesselIsActive"/> / <paramref name="vesselIsEva"/> (with
        /// <paramref name="evaCrewName"/>, the kerbal an EVA vessel carries) a vessel a take
        /// reads containers from? Never the active kerbal himself; without
        /// <paramref name="fromKerbal"/> every loaded vessel that is not a kerbal; with it,
        /// only the EVA kerbal of that exact name (ordinal).
        /// </summary>
        internal static bool IsTakeSourceVessel(
            bool vesselIsActive, bool vesselIsEva, string evaCrewName, string fromKerbal)
        {
            if (vesselIsActive) return false;
            if (string.IsNullOrEmpty(fromKerbal)) return !vesselIsEva;
            return vesselIsEva && string.Equals(evaCrewName, fromKerbal, StringComparison.Ordinal);
        }

        /// <summary>
        /// Chooses the container slot a take moves the part out of: among candidates
        /// storing <paramref name="partName"/> (ordinal) within
        /// <paramref name="reachMeters"/> (stock's <c>GameSettings.EVA_INVENTORY_RANGE</c>,
        /// the distance at which a kerbal can open a container's inventory), the NEAREST
        /// container, and inside it the LOWEST slot. Ties on distance keep the lower
        /// container index, so the choice is deterministic.
        /// </summary>
        internal static GroundTakeSourceChoice ChooseTakeSource(
            IEnumerable<GroundTakeCandidate> candidates, string partName, double reachMeters)
        {
            var choice = new GroundTakeSourceChoice
            {
                Decision = GroundTakeSourceDecision.NotStored,
                NearestDistanceMeters = double.MaxValue,
            };
            if (candidates == null || string.IsNullOrEmpty(partName)) return choice;
            bool found = false;
            GroundTakeCandidate best = default(GroundTakeCandidate);
            foreach (GroundTakeCandidate c in candidates)
            {
                if (c.PartName != partName) continue;
                if (c.DistanceMeters < choice.NearestDistanceMeters)
                    choice.NearestDistanceMeters = c.DistanceMeters;
                if (c.DistanceMeters > reachMeters) continue;
                bool better = !found
                    || c.DistanceMeters < best.DistanceMeters
                    || (c.DistanceMeters == best.DistanceMeters
                        && (c.ContainerIndex < best.ContainerIndex
                            || (c.ContainerIndex == best.ContainerIndex && c.Slot < best.Slot)));
                if (better)
                {
                    best = c;
                    found = true;
                }
            }
            if (found)
            {
                choice.Decision = GroundTakeSourceDecision.Found;
                choice.Candidate = best;
            }
            else if (choice.NearestDistanceMeters < double.MaxValue)
            {
                choice.Decision = GroundTakeSourceDecision.OutOfRange;
            }
            return choice;
        }

        /// <summary>A take completes once the kerbal's inventory holds the part AND the
        /// source slot no longer does, held for the settle window.</summary>
        internal static GroundScienceCompletionDecision DecideTakeCompletion(
            double elapsed, double budget, bool kerbalHoldsPart, bool sourceSlotCleared,
            int settledFrames)
        {
            if (kerbalHoldsPart && sourceSlotCleared && settledFrames >= SettleFrames)
                return GroundScienceCompletionDecision.CompleteOk;
            return elapsed >= budget
                ? GroundScienceCompletionDecision.Timeout
                : GroundScienceCompletionDecision.StillWaiting;
        }

        /// <summary>
        /// Whether a part fits the kerbal's inventory, by the arithmetic of stock's own
        /// player drop (decompiled <c>ModuleInventoryPart.PartDroppedOnInventory</c>, KSP
        /// 1.12.5): with a volume limit, refuse a non-cargo part (packed volume below 0) or
        /// one whose packed volume overflows the occupied volume; with a mass limit, refuse
        /// when the occupied mass plus the INCOMING part's mass (dry plus resources)
        /// overflows; the cheat skips both. Stock's public <c>HasCapacity</c> is not used:
        /// its mass test adds the inventory OWNER's mass instead of the incoming part's, so a
        /// kerbal already carrying a jetpack fails it for any part. Returns null when the
        /// part fits, else the limit it breaks: "not-cargo", "volume" or "mass".
        /// </summary>
        internal static string DecideTakeCapacity(
            float packedVolume, float volumeOccupied, float packedVolumeLimit,
            float partMass, float massOccupied, float massLimit, bool ignoreLimits)
        {
            if (ignoreLimits) return null;
            if (packedVolumeLimit > 0f)
            {
                if (packedVolume < 0f) return "not-cargo";
                if (packedVolume + volumeOccupied > packedVolumeLimit) return "volume";
            }
            if (massLimit > 0f && massOccupied + partMass > massLimit) return "mass";
            return null;
        }

        /// <summary>KSP's runtime part names use dots where the cfg used underscores.</summary>
        internal static string NormalizePartName(string raw)
            => string.IsNullOrEmpty(raw) ? raw : raw.Replace('_', '.');

        /// <summary>The lowest slot index whose stored part is <paramref name="partName"/>
        /// (ordinal match), or -1.</summary>
        internal static int FindSlotHolding(IEnumerable<KeyValuePair<int, string>> slots,
            string partName)
        {
            int best = -1;
            if (slots == null || string.IsNullOrEmpty(partName)) return best;
            foreach (var kv in slots)
            {
                if (kv.Value != partName) continue;
                if (best < 0 || kv.Key < best) best = kv.Key;
            }
            return best;
        }

        /// <summary>The injected key press is live on exactly the armed frame.</summary>
        internal static bool IsInjectedPressFrame(int armedFrame, int currentFrame)
            => armedFrame >= 0 && currentFrame == armedFrame;

        /// <summary>Frames an unplaceable preview is given before the face-away turn is
        /// applied again, counted from the last turn and, once a press went out, also from
        /// that press (the press's own settle window).</summary>
        internal const int ReTurnFrames = 60;

        /// <summary>Upper bound on the face-away re-turns of one placement.</summary>
        internal const int MaxReTurns = 8;

        /// <summary>Heading drift, in degrees, past which the seam re-asserts the chosen
        /// face-away heading. A kerbal turned with <c>Vessel.SetRotation</c> drifts back
        /// to face the hull within about a second (EVA-5/6/7 logs: re-turn angles of
        /// 146-166 degrees one second after a turn to 0).</summary>
        internal const double HeadingHoldToleranceDegrees = 10.0;

        /// <summary>Upper bound on heading re-assertions of one placement (about 20 s of
        /// frames); past it the bounded re-turns are the only correction left.</summary>
        internal const int MaxHeadingHolds = 1200;

        /// <summary>Offsets, in degrees about the local up axis, tried on successive
        /// face-away turns: straight away first, then fanned out, so a spot blocked by
        /// something other than the nearest vessel is not retried on the same line.</summary>
        private static readonly double[] TurnOffsetLadderDegrees = { 0.0, 30.0, -30.0, 60.0, -60.0 };

        /// <summary>The heading offset for face-away turn <paramref name="turnIndex"/> (0 is
        /// the first turn, n the n-th re-turn); the ladder repeats.</summary>
        internal static double TurnOffsetDegrees(int turnIndex)
        {
            if (turnIndex <= 0) return 0.0;
            return TurnOffsetLadderDegrees[turnIndex % TurnOffsetLadderDegrees.Length];
        }

        /// <summary>
        /// Should the face-away turn be applied again? The preview spot is re-read from
        /// <c>vesselTransform.forward</c> every frame, so a spot that stays unplaceable
        /// (the terrain ray lands on a hull collider) is retried with a fresh turn, a
        /// bounded number of times. A confirm press that did not land (the preview is
        /// still up past the press's settle window and the spot now reads blocked) does
        /// NOT end the retries: run <c>2026-09-27_1344</c> pressed once, the press missed,
        /// and the spot then stayed blocked for the whole 120 s budget.
        /// </summary>
        internal static bool ShouldReTurn(
            bool faceAway, bool previewBuilt, bool spotPlaceable, int pressesSoFar,
            int framesSinceTurn, int framesSinceLastPress, int reTurnsSoFar)
        {
            if (!faceAway || !previewBuilt || spotPlaceable) return false;
            if (reTurnsSoFar >= MaxReTurns) return false;
            if (pressesSoFar > 0 && framesSinceLastPress < ReTurnFrames) return false;
            return framesSinceTurn >= ReTurnFrames;
        }

        /// <summary>
        /// Should the seam re-assert the chosen face-away heading this poll? Only once a
        /// heading was chosen, only until the placement is confirmed, only past the drift
        /// tolerance, and at most <see cref="MaxHeadingHolds"/> times.
        /// </summary>
        internal static bool ShouldHoldHeading(
            bool faceAway, bool headingChosen, bool placementConfirmed,
            double driftDegrees, int holdsSoFar)
        {
            if (!faceAway || !headingChosen || placementConfirmed) return false;
            if (holdsSoFar >= MaxHeadingHolds) return false;
            return driftDegrees > HeadingHoldToleranceDegrees;
        }

        /// <summary>
        /// One poll of the confirm phase. <paramref name="previewUp"/> is stock's
        /// <c>selectedPart != null</c>; <paramref name="previewBuilt"/> its
        /// <c>partFullyCreated</c>; <paramref name="spotPlaceable"/> the conjunction the
        /// confirm branch itself tests (on terrain, inside the cap, no collisions).
        /// </summary>
        internal static GroundPlaceConfirmDecision DecideConfirm(
            bool previewUp, bool previewBuilt, bool spotPlaceable,
            int pressesSoFar, int framesSinceLastPress)
        {
            if (!previewUp) return GroundPlaceConfirmDecision.Wait;
            if (pressesSoFar > 0 && framesSinceLastPress < FramesBetweenPresses)
                return GroundPlaceConfirmDecision.Wait;
            if (pressesSoFar >= MaxConfirmPresses) return GroundPlaceConfirmDecision.GiveUp;
            if (!previewBuilt || !spotPlaceable) return GroundPlaceConfirmDecision.Wait;
            return GroundPlaceConfirmDecision.Press;
        }

        /// <summary>Place completes once the preview is gone, the slot is empty and the new
        /// ground vessel is loaded and has held that state for the settle window.</summary>
        internal static GroundScienceCompletionDecision DecidePlaceCompletion(
            double elapsed, double budget, bool previewGone, bool slotCleared,
            bool newVesselLoaded, int settledFrames)
        {
            if (previewGone && slotCleared && newVesselLoaded && settledFrames >= SettleFrames)
                return GroundScienceCompletionDecision.CompleteOk;
            return elapsed >= budget
                ? GroundScienceCompletionDecision.Timeout
                : GroundScienceCompletionDecision.StillWaiting;
        }

        /// <summary>Pickup completes once the ground vessel is gone and the kerbal's
        /// inventory holds the part again, held for the settle window.</summary>
        internal static GroundScienceCompletionDecision DecidePickupCompletion(
            double elapsed, double budget, bool vesselGone, bool inventoryHoldsPart,
            int settledFrames)
        {
            if (vesselGone && inventoryHoldsPart && settledFrames >= SettleFrames)
                return GroundScienceCompletionDecision.CompleteOk;
            return elapsed >= budget
                ? GroundScienceCompletionDecision.Timeout
                : GroundScienceCompletionDecision.StillWaiting;
        }

        internal static List<KeyValuePair<string, string>> BuildCompletePayload(
            EvaGroundScienceAction action, string partName, uint partPid, uint vesselPid,
            int slot, int presses, double distanceMeters)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionToken(action)),
                new KeyValuePair<string, string>("part", partName ?? string.Empty),
                new KeyValuePair<string, string>("partPid",
                    partPid.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("vesselPid",
                    vesselPid.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("slot",
                    slot.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("presses",
                    presses.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("distance",
                    distanceMeters.ToString("F2", CultureInfo.InvariantCulture)),
            };
    }
}
