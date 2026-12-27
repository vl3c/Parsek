using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a ghost map vessel is shown on one frame (map icons plan step 6). One mode per ghost
    /// per frame, decided once by the placement pass
    /// (<c>Parsek.GhostIconPlacementPass</c>, execution order -45: after the polyline decide pass
    /// at -50 publishes its heads, before stock <c>OrbitRendererBase.LateUpdate</c> at 0 reads the
    /// icon), and read by every surface that draws the ghost: the stock line, the stock icon and
    /// Parsek's plain marker. One record feeding all three is what rules out two icons for one
    /// ghost.
    /// </summary>
    internal enum GhostIconMode
    {
        /// <summary>Stock draws the ghost's conic line and its icon on it (the icon drive
        /// places it).</summary>
        Conic = 0,

        /// <summary>Stock draws the icon at the pose the placement pass wrote; the line is
        /// off.</summary>
        Placed = 1,

        /// <summary>No stock line or icon; Parsek's plain marker draws the ghost.</summary>
        Fallback = 2,

        /// <summary>Nothing draws the ghost (before its recording starts, or loop-hidden).</summary>
        Hidden = 3,
    }

    /// <summary>
    /// What the placement pass found as the ghost's pose this frame.
    /// </summary>
    internal enum GhostIconPoseKind
    {
        /// <summary>No pose was asked for (a conic frame).</summary>
        None = 0,

        /// <summary>A recorded pose: the published polyline head, the flight ghost model, or
        /// the recorded samples.</summary>
        Recorded = 1,

        /// <summary>The recording's orbit tail past its recorded points.</summary>
        Tail = 2,

        /// <summary>Before the recording starts, or the loop clock hides the member.</summary>
        BeforeStart = 3,

        /// <summary>Past the recording's end with nothing to place it on.</summary>
        PastEnd = 4,

        /// <summary>Any other refusal of the placement resolver.</summary>
        Refused = 5,
    }

    /// <summary>
    /// What the stock line rule (map icons plan step 7) found for a ghost whose line branch draws
    /// the conic: the stock line of a ghost map vessel is shown only when the conic's low point is
    /// above the surface or the arc clip is computed this frame, so a conic that dips under the
    /// ground is never drawn whole through the planet.
    /// </summary>
    internal enum GhostStockLineRule
    {
        /// <summary>The line branch does not draw the conic, so the rule was not asked.</summary>
        NotAsked = 0,

        /// <summary>The conic's low point is above the surface: the line may show whole.</summary>
        AboveSurface = 1,

        /// <summary>The low point is under the ground, and the arc clip draws only the recorded
        /// window this frame.</summary>
        Clipped = 2,

        /// <summary>The low point is under the ground and no clip is computed this frame: the
        /// stock line is held off (the frame is not Conic).</summary>
        HeldUnderground = 3,

        /// <summary>The ghost's map vessel carries a carrier orbit (map icons step 8: a whole-life
        /// ghost with no conic for this phase), never its path: the stock line is never shown
        /// and the frame is not Conic.</summary>
        Carrier = 4,

        /// <summary>The low point is under the ground and the arc clip would draw only the recorded
        /// window, but the zoom fade has taken the line's opacity to 0, so stock draws no line this
        /// frame. Held like <see cref="HeldUnderground"/> (the icon takes a pose and fades with the
        /// planet); the ghost is still on this conic, which the seam-crossing measure reads.</summary>
        HeldFadedOut = 5,

        /// <summary>The conic would come on for a few frames only (a short orbit piece between two
        /// flown legs, or any orbit piece at a high enough warp) and Parsek's own line has the arc
        /// queued: the stock line stays off and Parsek's line draws the arc, while the frame stays Conic, so the icon is on the orbit
        /// from its first frame (<see cref="GhostIconPlacement.IsConicTooShortToLight"/>).</summary>
        HeldShortPiece = 6,
    }

    /// <summary>
    /// One ghost map vessel's placement on one frame, and the per-scene store of the latest one
    /// per ghost. The placement pass writes it through <see cref="Record"/>; the line Postfix,
    /// the icon drive, the plain markers, the approach-mark and zoom-fade patches and the
    /// situation policy read it.
    /// </summary>
    internal struct GhostIconPlacement
    {
        public uint Pid;
        public int Frame;
        public GhostIconMode Mode;

        /// <summary>True when the stock icon is drawn this frame (Conic or Placed).</summary>
        public bool Shown;

        /// <summary>The line classifier's branch the mode came from.</summary>
        public string Branch;

        /// <summary>The stock line rule's answer for a conic branch (step 7).</summary>
        public GhostStockLineRule LineRule;

        public GhostIconPoseKind PoseKind;

        /// <summary>True when <see cref="BodyRelative"/>, <see cref="Body"/> and
        /// <see cref="Altitude"/> hold the pose this frame (a Placed or Fallback frame with a
        /// resolved pose).</summary>
        public bool HasPose;

        public CelestialBody Body;

        /// <summary>The pose minus the body centre, world axes (the floating origin moves the
        /// world position, not this).</summary>
        public Vector3d BodyRelative;

        /// <summary>Altitude of the pose above the body's sea level, metres.</summary>
        public double Altitude;

        /// <summary>The live UT the pose is for.</summary>
        public double UT;

        /// <summary>The recorded-clock instant the pose was resolved at (the published polyline
        /// head's UT or the sample UT after the loop clock) when <see cref="HasPose"/>, NaN
        /// otherwise. The map render tracer reads a backward step of it as a loop wrap.</summary>
        public double SampleUT;

        /// <summary>What answered the pose when <see cref="HasPose"/> (the placement log's
        /// <c>source=</c> token: <c>Mesh</c>, <c>Samples</c>, <c>Head</c>, <c>OrbitTail</c>,
        /// <c>TailSlide</c>), null otherwise.</summary>
        public string Source;

        /// <summary>Why a Hidden frame is hidden on purpose (map icons step 10): outside the loop
        /// window, or another member carries the replayed vessel's icon. Shown on every other
        /// frame. A ghost hidden on purpose stays a map vessel but leaves stock's lists
        /// (<see cref="IsListHidden"/>).</summary>
        public GhostIconGroupVisibility Visibility;

        /// <summary>The body of the conic the ghost flies while its line is held off
        /// (<see cref="IsOnHeldConic"/>), null on every other frame: the vessel's own orbit is then
        /// the carrier of its pose, not its path.</summary>
        public CelestialBody PathBody;
        public double PathSemiMajorAxis;
        public double PathEccentricity;

        /// <summary>This record with the conic the ghost flies.</summary>
        internal GhostIconPlacement WithPathConic(CelestialBody body, double semiMajorAxis, double eccentricity)
        {
            GhostIconPlacement r = this;
            r.PathBody = body;
            r.PathSemiMajorAxis = semiMajorAxis;
            r.PathEccentricity = eccentricity;
            return r;
        }

        /// <summary>The lower-case mode tokens the diagnostics write (the map geometry dump's
        /// <c>icon.mode</c>, the render composition manifest's <c>iconMode</c>).</summary>
        internal const string ModeTokenConic = "conic";
        internal const string ModeTokenPlaced = "placed";
        internal const string ModeTokenFallback = "fallback";
        internal const string ModeTokenHidden = "hidden";

        /// <summary>The token of "no placement record" (a ghost the pass did not see, or no map
        /// vessel at all).</summary>
        internal const string ModeTokenNone = "none";

        /// <summary>PURE: the diagnostics token of a mode, <see cref="ModeTokenNone"/> when there
        /// is no record.</summary>
        internal static string ModeToken(bool hasPlacement, GhostIconMode mode)
        {
            if (!hasPlacement)
                return ModeTokenNone;
            switch (mode)
            {
                case GhostIconMode.Conic: return ModeTokenConic;
                case GhostIconMode.Placed: return ModeTokenPlaced;
                case GhostIconMode.Fallback: return ModeTokenFallback;
                case GhostIconMode.Hidden: return ModeTokenHidden;
                default: return ModeTokenNone;
            }
        }

        private static readonly Dictionary<uint, GhostIconPlacement> latest =
            new Dictionary<uint, GhostIconPlacement>();

        /// <summary>Number of ghosts with a stored placement (tests and diagnostics).</summary>
        internal static int Count => latest.Count;

        /// <summary>Stores <paramref name="placement"/> as its ghost's latest one.</summary>
        internal static void Record(GhostIconPlacement placement)
        {
            latest[placement.Pid] = placement;
        }

        /// <summary>The ghost's placement, only when it was recorded on <paramref name="frame"/>.</summary>
        internal static bool TryGetThisFrame(uint pid, int frame, out GhostIconPlacement placement)
        {
            if (latest.TryGetValue(pid, out placement) && placement.Frame == frame)
                return true;
            placement = default(GhostIconPlacement);
            return false;
        }

        /// <summary>The ghost's latest placement, of any frame.</summary>
        internal static bool TryGetLatest(uint pid, out GhostIconPlacement placement)
        {
            return latest.TryGetValue(pid, out placement);
        }

        /// <summary>
        /// Map icons step 10: is the ghost kept Hidden on purpose this frame, so stock's lists drop
        /// it (the Tracking Station rows, the map filter counts)? Reads the ghost's latest record:
        /// the placement pass writes one every frame for a ghost it sees and forgets a vanished one.
        /// </summary>
        internal static bool IsListHidden(uint pid)
        {
            return latest.TryGetValue(pid, out GhostIconPlacement placement)
                && IsListHiddenRecord(placement);
        }

        /// <summary>PURE: does this record keep its ghost out of stock's lists? A Hidden frame
        /// with a step 10 reason.</summary>
        internal static bool IsListHiddenRecord(GhostIconPlacement placement)
        {
            return placement.Mode == GhostIconMode.Hidden
                && GhostIconCarrier.IsListHidden(placement.Visibility);
        }

        /// <summary>Drops one ghost's placement (its map vessel is gone).</summary>
        internal static void Forget(uint pid)
        {
            latest.Remove(pid);
        }

        /// <summary>Drops every placement (a scene change).</summary>
        internal static void Clear()
        {
            latest.Clear();
        }

        internal static void ResetForTesting()
        {
            latest.Clear();
        }

        /// <summary>
        /// PURE: does <paramref name="current"/> differ from the ghost's
        /// <paramref name="previous"/> record in what the placement log reports (mode, line branch,
        /// pose kind)? The branch names are literals, compared by value.
        /// </summary>
        internal static bool IsLoggedChange(GhostIconPlacement previous, GhostIconPlacement current)
        {
            return previous.Mode != current.Mode
                || previous.PoseKind != current.PoseKind
                || previous.LineRule != current.LineRule
                || previous.Visibility != current.Visibility
                || !string.Equals(previous.Branch, current.Branch, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// PURE: is a placement recorded on <paramref name="recordFrame"/> the one a physics tick
        /// on <paramref name="frame"/> re-applies? The pass writes in LateUpdate; the ticks of the
        /// next frame run before the next pass, so the record of this frame or the one before
        /// counts. An older record (the pass stopped placing the ghost) does not.
        /// </summary>
        internal static bool IsFreshForDrive(int recordFrame, int frame)
        {
            int age = frame - recordFrame;
            return age == 0 || age == 1;
        }

        /// <summary>
        /// PURE: does the placement pass need a pose for this frame? Only a conic frame whose
        /// icon the drive placed, on a branch with recorded bounds, needs none. The terminal
        /// branch (no bounds) asks too: it is Conic only when no recorded pose is at the head.
        /// </summary>
        internal static bool NeedsPose(bool conicBranch, bool conicIconShown, bool terminalBranch)
        {
            return !(conicBranch && conicIconShown && !terminalBranch);
        }

        /// <summary>
        /// PURE: the mode for one ghost on one frame.
        /// <list type="bullet">
        /// <item>A conic branch whose icon the drive placed is Conic, except on the terminal
        /// branch (a ghost with no recorded bounds, whose orbit came from a seed): there it is
        /// Conic only when no recorded pose is at the head (past the end, on the orbit tail, or
        /// any other refusal); a recorded pose places the icon there, and before the recording
        /// starts the ghost is hidden. This is the two-icons fix: a terminal-orbit ghost early
        /// in its flight no longer shows its icon on the seed conic while its recorded phase is
        /// drawn elsewhere.</item>
        /// <item>Every other frame takes its pose: a recorded or tail pose the writer accepted
        /// is Placed, one it refused is Fallback; before the start (or loop-hidden) is Hidden;
        /// any other refusal is Fallback, so the plain marker keeps its own route (the polyline
        /// ride) as today.</item>
        /// </list>
        /// </summary>
        internal static GhostIconMode ResolveMode(
            bool conicBranch,
            bool conicIconShown,
            bool terminalBranch,
            GhostIconPoseKind pose,
            bool writerAccepted)
        {
            if (conicBranch && conicIconShown)
            {
                if (!terminalBranch)
                    return GhostIconMode.Conic;
                if (pose == GhostIconPoseKind.Recorded)
                    return writerAccepted ? GhostIconMode.Placed : GhostIconMode.Fallback;
                if (pose == GhostIconPoseKind.BeforeStart)
                    return GhostIconMode.Hidden;
                return GhostIconMode.Conic;
            }
            switch (pose)
            {
                case GhostIconPoseKind.Recorded:
                case GhostIconPoseKind.Tail:
                    return writerAccepted ? GhostIconMode.Placed : GhostIconMode.Fallback;
                case GhostIconPoseKind.BeforeStart:
                    return GhostIconMode.Hidden;
                default:
                    return GhostIconMode.Fallback;
            }
        }

        /// <summary>
        /// PURE (map icons step 9): does a frame with no pose past the ghost's end take the
        /// ghost's final recorded pose instead? Only for a ghost held for its pending real spawn
        /// (a landed or splashed ending: the icon stays on the touchdown spot until the real
        /// vessel's own icon takes over). A terminal-branch ghost whose conic line is held under
        /// the ground past its end keeps the pose rule of any frame off the conic (Fallback, the
        /// plain marker where the resolver places it): its last recorded point is stale once the
        /// clock moves past the end, so the stock icon is never frozen there.
        /// </summary>
        internal static bool ShouldPlaceAtFinalPose(GhostIconPoseKind pose, bool finalPoseHold)
        {
            return pose == GhostIconPoseKind.PastEnd && finalPoseHold;
        }

        /// <summary>
        /// PURE: the instants a final pose is looked up at, in order: the recording's end (a
        /// surface ending holds its last sample up to it, an orbit tail reaches it), then its last
        /// sample. One instant when the two are equal or the end is not finite.
        /// </summary>
        internal static double[] ResolveFinalPoseUTs(double endUT, double lastPointUT)
        {
            if (double.IsNaN(endUT) || double.IsInfinity(endUT) || endUT == lastPointUT)
                return new[] { lastPointUT };
            return new[] { endUT, lastPointUT };
        }

        /// <summary>
        /// PURE: is a conic's low point above the surface? The periapsis radius
        /// <c>sma * (1 - ecc)</c> (valid for a hyperbola too, where sma and 1 - ecc are both
        /// negative) against the body's radius, the rule the polyline's below-surface test reads.
        /// A non-finite shape or radius is not above: nothing proves it.
        /// </summary>
        internal static bool IsLowPointAboveSurface(double semiMajorAxis, double eccentricity, double bodyRadius)
        {
            double periapsis = semiMajorAxis * (1.0 - eccentricity);
            if (double.IsNaN(periapsis) || double.IsInfinity(periapsis)
                || double.IsNaN(bodyRadius) || double.IsInfinity(bodyRadius))
                return false;
            return periapsis > bodyRadius;
        }

        /// <summary>
        /// PURE: the stock line rule (step 7) for one ghost on one frame. Not asked when the line
        /// branch does not draw the conic; otherwise the line may show when the low point is
        /// above the surface, or when the arc clip is computed this frame (the line then draws
        /// only the recorded window); else it is held off. A conic branch over a carrier orbit (map
        /// icons step 8) is <see cref="GhostStockLineRule.Carrier"/>, whatever the shape of the
        /// carrier: it is never the path, so its line never shows. <paramref name="lineFadedOut"/>: the zoom fade will have the
        /// line at opacity 0 when stock draws this frame (its own step included, or the first frame of
        /// a line that comes back is held off for nothing), where stock's <c>DrawOrbit</c> returns before it recomputes the spline,
        /// so a clip that would run on a drawn line does not run
        /// (<see cref="GhostStockLineRule.HeldFadedOut"/>).
        /// </summary>
        internal static GhostStockLineRule ResolveLineRule(
            bool conicBranch, bool lowPointAboveSurface, bool clipThisFrame, bool carrierOrbit = false,
            bool lineFadedOut = false)
        {
            if (!conicBranch)
                return GhostStockLineRule.NotAsked;
            if (carrierOrbit)
                return GhostStockLineRule.Carrier;
            if (lowPointAboveSurface)
                return GhostStockLineRule.AboveSurface;
            if (!clipThisFrame)
                return GhostStockLineRule.HeldUnderground;
            return lineFadedOut ? GhostStockLineRule.HeldFadedOut : GhostStockLineRule.Clipped;
        }

        /// <summary>
        /// PURE: does the line branch still draw the conic once the stock line rule is applied?
        /// A held line turns the frame into one that takes a pose, like any other frame off the
        /// conic.
        /// </summary>
        internal static bool IsConicAfterLineRule(bool conicBranch, GhostStockLineRule rule)
        {
            return conicBranch
                && rule != GhostStockLineRule.HeldUnderground
                && rule != GhostStockLineRule.HeldFadedOut
                && rule != GhostStockLineRule.Carrier;
        }

        /// <summary>
        /// PURE: is a Placed ghost still on its own conic, only its line being held off (faded out,
        /// or under the ground with no clip)? On any other Placed frame it follows recorded points,
        /// a tail or a carrier, and the conic put aside is one it has left.
        /// </summary>
        internal static bool IsOnHeldConic(GhostIconMode mode, GhostStockLineRule rule)
        {
            return mode == GhostIconMode.Placed
                && (rule == GhostStockLineRule.HeldFadedOut || rule == GhostStockLineRule.HeldUnderground);
        }

        /// <summary>
        /// PURE: is the stock line of a ghost with a map vessel shown this frame, as its
        /// placement record says? On a Conic frame whose line rule does not hold it for a short
        /// piece (<see cref="GhostStockLineRule.HeldShortPiece"/>). Without a record this frame (the
        /// pass did not see the ghost) the line Postfix decides from the branch, and the answer
        /// stays "shown", today's reading.
        /// </summary>
        internal static bool IsStockLineShownByPlacement(
            bool hasPlacementThisFrame, GhostIconMode mode,
            GhostStockLineRule lineRule = GhostStockLineRule.NotAsked)
        {
            return !hasPlacementThisFrame
                || (mode == GhostIconMode.Conic && lineRule != GhostStockLineRule.HeldShortPiece);
        }

        /// <summary>The fewest frames a stock line that was off has to stay on to be lit: the
        /// frame window in which the render trace calls an off and on pair a blink.</summary>
        internal const int MinLitLineFrames = 8;

        /// <summary>
        /// PURE: does the conic the head is on end within <see cref="MinLitLineFrames"/> frames, so
        /// its stock line would only flash? Asked for a line that was off on the ghost's previous
        /// record: a line already lit is never taken off here. The frames left are the time to the
        /// conic's end over the clock's step since that record, so the answer follows the warp.
        /// A line already held is let on only with twice the frames left (the clock steps by whole
        /// physics ticks, so one frame's step can be double the next one's) and stays held on a
        /// frame the clock stood still. A previous record with no usable step (the clock went back,
        /// a non-finite bound) never holds, nor does a conic whose end is already past.
        /// </summary>
        internal static bool IsConicTooShortToLight(
            bool previousLineShown, bool previousHeld, int previousFrame, double previousUT,
            int frame, double ut, double conicEndUT)
        {
            int frames = frame - previousFrame;
            double step = ut - previousUT;
            double left = conicEndUT - ut;
            if (previousLineShown || frames <= 0 || double.IsNaN(step) || double.IsInfinity(step) || step < 0.0
                || double.IsNaN(left) || double.IsInfinity(left) || left < 0.0)
                return false;
            if (step == 0.0)
                return previousHeld;
            return left <= step / frames * MinLitLineFrames * (previousHeld ? 2 : 1);
        }

        /// <summary>
        /// PURE: the line Postfix's last check of the rule, at the point of truth: a shown line
        /// whose conic dips under the ground stays shown only when the arc clip ran this frame.
        /// The placement pass predicts the same answer, so this holds a line off only when the
        /// prediction and stock disagree.
        /// </summary>
        internal static bool ShouldHoldLineAtDraw(bool lineActive, bool lowPointAboveSurface, bool clippedThisFrame)
        {
            return lineActive && !lowPointAboveSurface && !clippedThisFrame;
        }

        /// <summary>The lower-case tokens the placement log writes for <see cref="GhostStockLineRule"/>.</summary>
        internal static string LineRuleToken(GhostStockLineRule rule)
        {
            switch (rule)
            {
                case GhostStockLineRule.AboveSurface: return "above";
                case GhostStockLineRule.Clipped: return "clipped";
                case GhostStockLineRule.HeldUnderground: return "held-underground";
                case GhostStockLineRule.Carrier: return "carrier";
                case GhostStockLineRule.HeldFadedOut: return "held-faded-out";
                case GhostStockLineRule.HeldShortPiece: return "held-short-piece";
                default: return "-";
            }
        }

        /// <summary>
        /// PURE: does Parsek's plain marker draw for a ghost that has a map vessel? With a
        /// placement this frame, exactly on a Fallback frame: a Conic or Placed frame shows the
        /// stock icon and a Hidden frame shows nothing. Without one (the pass did not see the
        /// ghost this frame), <paramref name="legacyDecision"/> answers as before.
        /// </summary>
        internal static bool ShouldDrawPlainMarker(
            bool hasPlacementThisFrame, GhostIconMode mode, bool legacyDecision)
        {
            return hasPlacementThisFrame ? mode == GhostIconMode.Fallback : legacyDecision;
        }

        /// <summary>
        /// PURE: the situation policy's per-frame "inside the atmosphere" input. A placement
        /// with a pose answers from its own body and altitude; otherwise the orbit's own
        /// altitude at the current UT does (<paramref name="orbitInside"/>). Never the vessel's
        /// measured static pressure: a ghost's transform is not where stock measures it.
        /// </summary>
        internal static bool ResolveInsideAtmosphere(
            bool havePlacementPose,
            bool placementBodyHasAtmosphere,
            double placementAltitude,
            double placementAtmosphereDepth,
            bool orbitInside)
        {
            if (!havePlacementPose || double.IsNaN(placementAltitude)
                || double.IsInfinity(placementAltitude))
                return orbitInside;
            return placementBodyHasAtmosphere && placementAltitude < placementAtmosphereDepth;
        }

        /// <summary>The eastward nudge, m/s, added to a degenerate carrier seed velocity.</summary>
        internal const double CarrierSeedNudgeSpeed = 0.5;

        /// <summary>
        /// PURE: the seed velocity a carrier orbit (a Placed ghost's orbit, never its path) is
        /// built from. A velocity under <see cref="CarrierSeedNudgeSpeed"/> or a purely radial one
        /// (<see cref="OrbitReseed.ClassifyDegenerateStateVectorSeed"/>) gets a
        /// <see cref="CarrierSeedNudgeSpeed"/> eastward nudge: east is the body's spin axis crossed
        /// with the position, or any direction perpendicular to the position on the spin axis
        /// itself. Any other velocity goes in unchanged. Both vectors are body-relative in one
        /// frame. The Placed writer reseeds with it every frame; the whole-life create (map icons
        /// step 8) seeds the first carrier with it.
        /// </summary>
        internal static Vector3d ComputeCarrierSeedVelocity(
            Vector3d bodyRelative, Vector3d velocity, Vector3d spinAxis, out bool nudged)
        {
            nudged = false;
            if (!IsFiniteVector(velocity))
                velocity = Vector3d.zero;
            string degenerate = OrbitReseed.ClassifyDegenerateStateVectorSeed(bodyRelative, velocity);
            bool radial = degenerate == OrbitReseed.DegenerateSeedVelocityRadial;
            if (velocity.magnitude >= CarrierSeedNudgeSpeed && !radial)
                return velocity;
            nudged = true;
            return velocity + EastUnit(bodyRelative, spinAxis) * CarrierSeedNudgeSpeed;
        }

        /// <summary>PURE: the unit eastward direction at a body-relative position.</summary>
        internal static Vector3d EastUnit(Vector3d bodyRelative, Vector3d spinAxis)
        {
            Vector3d east = Vector3d.Cross(spinAxis, bodyRelative);
            if (east.magnitude > 1e-9 * (bodyRelative.magnitude + 1.0) && IsFiniteVector(east))
                return east.normalized;
            // On the spin axis (or no axis): any direction perpendicular to the position.
            Vector3d trial = System.Math.Abs(bodyRelative.x) < System.Math.Abs(bodyRelative.z)
                ? new Vector3d(1, 0, 0)
                : new Vector3d(0, 0, 1);
            Vector3d perpendicular = Vector3d.Cross(trial, bodyRelative);
            if (perpendicular.magnitude > 1e-12)
                return perpendicular.normalized;
            return new Vector3d(1, 0, 0);
        }

        private static bool IsFiniteVector(Vector3d v)
        {
            return !double.IsNaN(v.x) && !double.IsInfinity(v.x)
                && !double.IsNaN(v.y) && !double.IsInfinity(v.y)
                && !double.IsNaN(v.z) && !double.IsInfinity(v.z);
        }
    }
}
