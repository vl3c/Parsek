// ParsekTestCommandAddon partial: the EvaGroundScience seam-verb body (coverage wave 10).
// =====================================================================================
// Thin Unity applier for the EVA ground-science place / pick-up verb. Decisions live in the
// pure sibling TestCommandEvaGroundScience (xUnit-covered); this file samples live KSP
// state and calls the stock player entry points:
//
//   PLACE  - ModuleInventoryPart.DeployInventoryItem(slot), the method the inventory PAW
//            slot icon calls (UIPartActionInventory.StartPartPlacement), then ONE frame of
//            the EVA jump key, the binding ModuleInventoryPart.OnUpdate reads to confirm a
//            placement. The press is a Harmony prefix on KeyBinding.GetKeyDown answering
//            true for the GameSettings.EVA_Jump instance on the armed frame only (and never
//            through a held input lock); it is installed for the press and removed as soon
//            as the preview is gone. Stock then runs DeployGroundPart -> AddVessel, and the
//            new vessel's ModuleGroundSciencePart.OnStart fires onGroundSciencePartDeployed.
//   PICKUP - the ground part's own "Pick Up" KSPEvent (ModuleGroundPart.RetrievePart),
//            invoked through its BaseEvent exactly as the PAW button does. Stock fires
//            onGroundSciencePartRemoved from inside it and then kills the ground vessel.
//   TAKE   - the inventory window drag from a nearby container into the kerbal's own
//            inventory: the two calls stock's UIPartActionInventorySlot makes at the ends
//            of that drag, ClearPartAtSlot on the source slot and StoreCargoPartAtSlot on
//            the destination slot (here with the source's own stored ProtoPartSnapshot, so
//            the part keeps its identity). Gated by stock's own limits: the container must
//            be within GameSettings.EVA_INVENTORY_RANGE and the kerbal's inventory must
//            have a free slot and room for the part (40 L / 0.065 t on a stock kerbal), by
//            the arithmetic of stock's player drop (DecideTakeCapacity; stock's public
//            HasCapacity adds the owner's mass, not the part's), so a take never carries
//            more than a player could.
//   STEP   - the strides a player walks between a container and the spot a part goes: the
//            kerbal is set down on the terrain at a requested horizontal distance from an
//            anchor vessel, along an explicit compass bearing from it (bearing=) or else
//            straight out along his own bearing (Vessel.SetPosition to the PQS terrain
//            height plus a small lift, velocity zeroed, g-forces ignored for the move), then
//            left to settle by gravity. KSP has no walk API a seam can drive, so the move is
//            a teleport; each part's CollisionEnhancer skips its next frames first, or its
//            anti-tunnelling linecast puts a standing kerbal straight back. Completion is the
//            kerbal landed on the target spot (bounded re-moves while he is off it). Inside a
//            live recording it leaves a jump in the kerbal's trajectory (the ghost slides
//            between the two spots); no recorder path or analyzer rule treats a same-body
//            position jump as a boundary or a defect.
//
// The seam fires NO GameEvent itself: the recorder witness is whatever stock fires.
// Private stock fields (selectedPart, partFullyCreated, placementonTerrain,
// placementInsideCap) are READ by reflection for the confirm gate and the timeout
// diagnostics; nothing private is written or called.
//
// faceAway=true turns the kerbal away from the nearest other vessel first and then HOLDS
// that heading until the placement is confirmed: a kerbal turned by Vessel.SetRotation
// drifts back to face the hull within about a second, and stock reads the preview spot
// off vesselTransform.forward every frame (EVA-GROUND-SCIENCE-PLACEMENT-TIMEOUT-FLAKE).
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The one-frame EVA jump key press behind <c>EvaGroundScience action=place</c>.
    /// Deliberately NOT a <c>[HarmonyPatch]</c> class: <c>ParsekHarmony</c> applies every
    /// attributed class at startup, and this prefix must exist only while a seam command
    /// is pressing the key.
    /// </summary>
    internal static class EvaJumpKeyPressInjection
    {
        internal const string HarmonyId = "com.parsek.testseam.evajump";

        private static Harmony harmony;
        internal static bool Installed { get; private set; }

        /// <summary>The frame the press is live on; -1 when none is armed.</summary>
        internal static int ArmedFrame = -1;

        /// <summary>How many GetKeyDown(EVA_Jump) calls the press answered true.</summary>
        internal static int AnsweredCount;

        private static MethodInfo Target()
            => AccessTools.Method(typeof(KeyBinding), nameof(KeyBinding.GetKeyDown),
                new[] { typeof(bool) });

        internal static bool Install()
        {
            if (Installed) return true;
            MethodInfo target = Target();
            MethodInfo prefix = typeof(EvaJumpKeyPressInjection).GetMethod(nameof(Prefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null || prefix == null)
            {
                ParsekLog.Warn("TestCommands", "evagroundscience key injection target missing "
                    + "target=" + (target != null) + " prefix=" + (prefix != null));
                return false;
            }
            if (harmony == null) harmony = new Harmony(HarmonyId);
            harmony.Patch(target, new HarmonyMethod(prefix));
            Installed = true;
            ParsekLog.Info("TestCommands", "evagroundscience key injection installed id=" + HarmonyId);
            return true;
        }

        internal static void Remove()
        {
            ArmedFrame = -1;
            if (!Installed) return;
            try
            {
                harmony.UnpatchAll(HarmonyId);
                Installed = false;
                ParsekLog.Info("TestCommands", "evagroundscience key injection removed id=" + HarmonyId);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("TestCommands", "evagroundscience key injection unpatch failed: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool Prefix(KeyBinding __instance, bool ignoreInputLock, ref bool __result)
        {
            if (!TestCommandEvaGroundScience.IsInjectedPressFrame(ArmedFrame, Time.frameCount))
                return true;
            if (!ReferenceEquals(__instance, GameSettings.EVA_Jump))
                return true;
            // A real key press is silent through a held input lock; so is this one.
            if (__instance.IsLocked() && !ignoreInputLock)
                return true;
            __result = true;
            AnsweredCount++;
            return false;
        }
    }

    public partial class ParsekTestCommandAddon
    {
        private static readonly FieldInfo InvSelectedPartField =
            typeof(ModuleInventoryPart).GetField("selectedPart", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InvPartFullyCreatedField =
            typeof(ModuleInventoryPart).GetField("partFullyCreated", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InvOnTerrainField =
            typeof(ModuleInventoryPart).GetField("placementonTerrain", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InvGridField =
            typeof(ModuleInventoryPart).GetField("grid", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InvInsideCapField =
            typeof(ModuleInventoryPart).GetField("placementInsideCap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InvTerrainHitField =
            typeof(ModuleInventoryPart).GetField("positionFromTerrainHit", BindingFlags.Instance | BindingFlags.NonPublic);

        // ----- EvaGroundScience two-phase state (re-armed wholesale in EvaGroundScienceImpl) -----
        private EvaGroundScienceAction groundSciAction;
        private string groundSciPart;
        private Vessel groundSciKerbal;
        private ModuleInventoryPart groundSciInventory;
        private int groundSciSlot;
        private bool groundSciDeployCalled;
        private int groundSciDeployFrame;
        private int groundSciPresses;
        private int groundSciLastPressFrame;
        private bool groundSciPreviewSeen;
        // holdSeconds= on place: how long the preview stays up before the first press, and when
        // it first showed (real time; NaN before).
        private double groundSciHoldSeconds;
        private double groundSciPreviewUpAt = double.NaN;
        // then=hold on place: end the step with the part in the hand, no confirm press.
        private bool groundSciEndHeld;
        private bool groundSciPreviewGone;
        private HashSet<uint> groundSciPreExistingVessels;
        private Vessel groundSciTarget;
        private uint groundSciTargetPartPid;
        private uint groundSciTargetVesselPid;
        private double groundSciDistance;
        private int groundSciSettledFrames;
        private bool groundSciFaceAway;
        private int groundSciTurnFrame;
        private int groundSciReTurns;
        private bool groundSciOpenedPaw;
        // The chosen face-away heading, in the body's own frame so the floating origin
        // and Krakensbane cannot move it; valid while groundSciHeadingChosen.
        private Vector3 groundSciHeadingBodyLocal;
        private bool groundSciHeadingChosen;
        private int groundSciHeadingHolds;
        // Take only: the container the part comes out of and its slot.
        private ModuleInventoryPart groundSciTakeSource;
        private int groundSciTakeSourceSlot;
        // Step only: the anchor vessel and the requested horizontal distance from it.
        private Vessel groundSciStepAnchor;
        private double groundSciStepDistance;
        // Step only: the target spot on the body's grid (the floating origin moves world
        // positions between frames), and the moves made toward it.
        private double groundSciStepTargetLat;
        private double groundSciStepTargetLon;
        private int groundSciStepMoves;
        private int groundSciStepLastMoveFrame;
        private int groundSciStepRecovers;
        private string groundSciStepGroundSource;
        // Step only: On_ladderLetGo attempts for a kerbal who starts the step on a ladder.
        private int groundSciStepLadderAttempts;

        private void EvaGroundScienceImpl(ParsedCommand cmd)
        {
            string actionArg = ArgOrNull(cmd, TestCommandEvaGroundScience.ActionArg);
            if (!TestCommandEvaGroundScience.TryParseAction(actionArg, out EvaGroundScienceAction action))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=bad-action action={actionArg ?? "<none>"}");
                SetExecResult("REJECTED", null, "bad-action");
                return;
            }
            string part = TestCommandEvaGroundScience.NormalizePartName(
                ArgOrNull(cmd, TestCommandEvaGroundScience.PartArg));
            uint stepAnchorPid = 0;
            double stepDistance = 0;
            bool stepHasBearing = false;
            double stepBearing = 0;
            if (action == EvaGroundScienceAction.Step)
            {
                if (!TestCommandEvaGroundScience.TryParseStepArgs(
                        ArgOrNull(cmd, TestCommandEvaGroundScience.AnchorArg),
                        ArgOrNull(cmd, TestCommandEvaGroundScience.DistanceArg),
                        out stepAnchorPid, out stepDistance, out string stepError)
                    || !TestCommandEvaGroundScience.TryParseStepBearing(
                        ArgOrNull(cmd, TestCommandEvaGroundScience.BearingArg),
                        out stepHasBearing, out stepBearing, out stepError))
                {
                    ParsekLog.Warn(Tag, $"evagroundscience refused reason={stepError}");
                    SetExecResult("REJECTED", null, stepError);
                    return;
                }
                if (string.IsNullOrEmpty(part)) part = "-";
            }
            // A detach names the part it takes off with target=; the applier sets the part.
            if (action == EvaGroundScienceAction.Detach && string.IsNullOrEmpty(part)) part = "-";
            double holdSeconds = 0;
            if (action == EvaGroundScienceAction.Place
                && !TestCommandEvaGroundScience.TryParseHoldSeconds(
                    ArgOrNull(cmd, TestCommandEvaGroundScience.HoldSecondsArg), out holdSeconds, out string holdError))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason={holdError}");
                SetExecResult("REJECTED", null, holdError);
                return;
            }
            bool endHeld = false;
            if (action == EvaGroundScienceAction.Place
                && !TestCommandEvaGroundScience.TryParsePlaceThen(
                    ArgOrNull(cmd, TestCommandEvaGroundScience.PlaceThenArg), out endHeld, out string thenError))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason={thenError} "
                    + $"then={ArgOrNull(cmd, TestCommandEvaGroundScience.PlaceThenArg)}");
                SetExecResult("REJECTED", null, thenError);
                return;
            }
            if (string.IsNullOrEmpty(part))
            {
                ParsekLog.Warn(Tag, "evagroundscience refused reason=missing-part");
                SetExecResult("REJECTED", null, "missing-part");
                return;
            }

            Vessel active = FlightGlobals.ActiveVessel;
            KerbalEVA evaCtl = active != null ? active.FindPartModuleImplementing<KerbalEVA>() : null;
            ModuleInventoryPart inv = active != null ? active.FindPartModuleImplementing<ModuleInventoryPart>() : null;
            if (evaCtl == null)
            {
                ParsekLog.Warn(Tag, "evagroundscience refused reason=not-eva");
                SetExecResult("REJECTED", null, "not-eva");
                return;
            }
            if (inv == null || inv.storedParts == null)
            {
                ParsekLog.Warn(Tag, "evagroundscience refused reason=no-inventory");
                SetExecResult("REJECTED", null, "no-inventory");
                return;
            }

            groundSciAction = action;
            groundSciPart = part;
            groundSciKerbal = active;
            groundSciInventory = inv;
            groundSciSlot = -1;
            groundSciDeployCalled = false;
            groundSciDeployFrame = -1;
            groundSciPresses = 0;
            groundSciLastPressFrame = -1;
            groundSciPreviewSeen = false;
            groundSciPreviewGone = false;
            groundSciHoldSeconds = holdSeconds;
            groundSciEndHeld = endHeld;
            groundSciPreviewUpAt = double.NaN;
            groundSciPreExistingVessels = new HashSet<uint>();
            groundSciTarget = null;
            groundSciTargetPartPid = 0;
            groundSciTargetVesselPid = 0;
            groundSciDistance = 0.0;
            groundSciSettledFrames = 0;
            groundSciFaceAway = ArgOrNull(cmd, TestCommandEvaGroundScience.FaceAwayArg) == "true";
            groundSciTurnFrame = -1;
            groundSciReTurns = 0;
            groundSciOpenedPaw = false;
            groundSciHeadingBodyLocal = Vector3.zero;
            groundSciHeadingChosen = false;
            groundSciHeadingHolds = 0;
            groundSciTakeSource = null;
            groundSciTakeSourceSlot = -1;
            groundSciStepAnchor = null;
            groundSciStepDistance = stepDistance;
            groundSciStepTargetLat = 0;
            groundSciStepTargetLon = 0;
            groundSciStepMoves = 0;
            groundSciStepLastMoveFrame = -1;
            groundSciStepRecovers = 0;
            groundSciStepGroundSource = null;
            groundSciStepLadderAttempts = 0;
            EvaJumpKeyPressInjection.Remove();
            EvaJumpKeyPressInjection.AnsweredCount = 0;
            ResetConstructionState();

            if (action == EvaGroundScienceAction.Attach)
                StartConstructionAttach(cmd, active, inv, part);
            else if (action == EvaGroundScienceAction.Swap)
                StartConstructionSwap(cmd, active, inv, part);
            else if (action == EvaGroundScienceAction.Detach)
                StartConstructionDetach(cmd, active, inv);
            else if (action == EvaGroundScienceAction.Place)
                StartGroundPlace(active, inv, part);
            else if (action == EvaGroundScienceAction.Take)
                StartGroundTake(active, inv, part, ArgOrNull(cmd, TestCommandEvaGroundScience.FromArg));
            else if (action == EvaGroundScienceAction.Step)
                StartGroundStep(active, stepAnchorPid, stepDistance, stepHasBearing, stepBearing);
            else
                StartGroundPickup(active, inv, part);
        }

        private void StartGroundStep(Vessel kerbal, uint anchorPid, double distance,
            bool hasBearing, double bearingDegrees)
        {
            Vessel anchor = null;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null && v != kerbal && v.persistentId == anchorPid) { anchor = v; break; }
            if (anchor == null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=step-anchor-not-loaded anchor={anchorPid}");
                SetExecResult("REJECTED", null, "step-anchor-not-loaded");
                return;
            }
            CelestialBody body = kerbal.mainBody;
            if (body == null || anchor.mainBody != body)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=step-body-mismatch anchor={anchorPid}");
                SetExecResult("REJECTED", null, "step-body-mismatch");
                return;
            }
            Vector3d anchorPos = anchor.transform.position;
            Vector3d up = (anchorPos - body.position).normalized;
            Vector3d kerbalOffset = Vector3d.Exclude(up, (Vector3d)kerbal.transform.position - anchorPos);
            double lat;
            double lon;
            if (hasBearing)
            {
                // A compass bearing from the anchor, on the body's own latitude / longitude
                // grid, so a lane's layout does not depend on which way the anchor or the
                // kerbal happens to face.
                body.GetLatLonAlt(anchorPos, out double anchorLat, out double anchorLon, out _);
                TestCommandEvaGroundScience.OffsetLatLonAlongBearing(
                    anchorLat, anchorLon, bearingDegrees,
                    distance, (anchorPos - body.position).magnitude, out lat, out lon);
            }
            else
            {
                Vector3d east = Vector3d.Exclude(up, (Vector3d)anchor.transform.right).normalized;
                if (east.sqrMagnitude < 1e-6) east = Vector3d.Cross(up, Vector3d.forward).normalized;
                Vector3d north = Vector3d.Cross(up, east).normalized;
                TestCommandEvaGroundScience.StepHorizontalOffset(
                    Vector3d.Dot(kerbalOffset, east), Vector3d.Dot(kerbalOffset, north), distance,
                    1.0, 0.0, out double ox, out double oz);
                Vector3d target = anchorPos + east * ox + north * oz;
                body.GetLatLonAlt(target, out lat, out lon, out _);
            }
            double terrain = body.TerrainAltitude(lat, lon, false);
            double before = kerbalOffset.magnitude;

            groundSciStepAnchor = anchor;
            groundSciStepTargetLat = lat;
            groundSciStepTargetLon = lon;
            ParsekLog.Info(Tag, $"evagroundscience step start kerbal={kerbal.vesselName} anchor={anchor.vesselName} "
                + $"anchorPid={anchorPid} from={before.ToString("F2", CultureInfo.InvariantCulture)} "
                + $"to={distance.ToString("F2", CultureInfo.InvariantCulture)} "
                + $"lat={lat.ToString("F6", CultureInfo.InvariantCulture)} lon={lon.ToString("F6", CultureInfo.InvariantCulture)} "
                + $"terrain={terrain.ToString("F2", CultureInfo.InvariantCulture)} situation={kerbal.situation} "
                + $"bearing={(hasBearing ? bearingDegrees.ToString("F1", CultureInfo.InvariantCulture) : "own")}");
            KerbalEVA startEva = kerbal.FindPartModuleImplementing<KerbalEVA>();
            if (startEva != null && startEva.OnALadder)
            {
                // A kerbal on a ladder is held to it; the completion poll lets go first
                // (stock's own On_ladderLetGo, from a state that registers it), then moves.
                ParsekLog.Info(Tag, $"evagroundscience step deferred kerbal={kerbal.vesselName} reason=on-ladder "
                    + $"fsm={FsmStateName(startEva)}");
                SetExecResult(PendingVerdict, null, null);
                return;
            }
            if (startEva != null && startEva.isRagdoll)
            {
                // A ragdolled kerbal is several jointed bodies; moving one of them tears him
                // apart. The completion poll gets him up first, then makes the move.
                ParsekLog.Info(Tag, $"evagroundscience step deferred kerbal={kerbal.vesselName} reason=ragdolled");
                SetExecResult(PendingVerdict, null, null);
                return;
            }
            if (!TryMoveKerbalToStepTarget(kerbal))
            {
                SetExecResult("ERROR", null, "step-threw");
                return;
            }
            SetExecResult(PendingVerdict, null, null);
        }

        // KerbalEVA's private ground anchor (decompiled KSP 1.12.5): AnchorUpdate, run from
        // KerbalEVA.LateUpdate, adds a FixedJoint with no connected body (a joint to the world
        // at the kerbal's pose) once he has stood landed, slow and idle for 0.5 s
        // (kerbalAnchorTimeThreshold), and RemoveRBAnchor destroys it and resets the counter.
        private static readonly MethodInfo EvaRemoveAnchorMethod =
            AccessTools.Method(typeof(KerbalEVA), "RemoveRBAnchor");
        private static readonly FieldInfo EvaIsAnchoredField =
            AccessTools.Field(typeof(KerbalEVA), "isAnchored");

        /// <summary>
        /// One step move. (1) Release KerbalEVA's ground anchor: an idle kerbal is held by a
        /// FixedJoint to the world, which pulled every teleport of a standing kerbal straight
        /// back (EVA-8 `2026-09-29_1711_a2`: every step after the first read the same 13.04 m);
        /// stock re-anchors him at the new spot once he stands idle there. (2) Tell every
        /// part's CollisionEnhancer to skip its next physics frames (see
        /// <see cref="TestCommandEvaGroundScience.StepCollisionSkipFrames"/>). (3) Set him down
        /// at the target's PQS terrain height plus the lift and write every rigidbody's pose to
        /// match its transform, velocities zeroed, so the physics pose and the transform agree.
        /// </summary>
        private bool TryMoveKerbalToStepTarget(Vessel kerbal)
        {
            CelestialBody body = kerbal != null ? kerbal.mainBody : null;
            if (body == null) return false;
            try
            {
                KerbalEVA eva = kerbal.FindPartModuleImplementing<KerbalEVA>();
                bool wasAnchored = false;
                bool anchorReleased = false;
                if (eva != null && EvaIsAnchoredField != null)
                    wasAnchored = (bool)EvaIsAnchoredField.GetValue(eva);
                if (eva != null && EvaRemoveAnchorMethod != null)
                {
                    EvaRemoveAnchorMethod.Invoke(eva, null);
                    anchorReleased = EvaIsAnchoredField == null || !(bool)EvaIsAnchoredField.GetValue(eva);
                }
                int enhancers = 0;
                foreach (Part p in kerbal.parts)
                {
                    if (p == null) continue;
                    foreach (CollisionEnhancer ce in p.GetComponents<CollisionEnhancer>())
                    {
                        if (ce == null) continue;
                        ce.framesToSkip = Math.Max(ce.framesToSkip,
                            TestCommandEvaGroundScience.StepCollisionSkipFrames);
                        enhancers++;
                    }
                }
                double terrain = body.TerrainAltitude(groundSciStepTargetLat, groundSciStepTargetLon, false);
                double feetDepth = MeasureKerbalFeetDepth(kerbal);
                double groundAlt = RaycastGroundAltitude(body, groundSciStepTargetLat, groundSciStepTargetLon, terrain);
                double setDownAlt = TestCommandEvaGroundScience.StepSetDownAltitude(
                    groundAlt, terrain, feetDepth, kerbal.terrainAltitude, out string groundSource, out bool guarded);
                groundSciStepGroundSource = groundSource;
                Vector3d world = body.GetWorldSurfacePosition(groundSciStepTargetLat, groundSciStepTargetLon,
                    setDownAlt);
                kerbal.IgnoreGForces(240);
                kerbal.SetPosition(world);
                kerbal.SetWorldVelocity(Vector3d.zero);
                int bodies = 0;
                foreach (Part p in kerbal.parts)
                {
                    if (p == null) continue;
                    foreach (Rigidbody rb in p.GetComponentsInChildren<Rigidbody>())
                    {
                        if (rb == null) continue;
                        rb.position = rb.transform.position;
                        rb.rotation = rb.transform.rotation;
                        if (!rb.isKinematic)
                        {
                            rb.velocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                        bodies++;
                    }
                }
                groundSciStepMoves++;
                groundSciStepLastMoveFrame = Time.frameCount;
                groundSciSettledFrames = 0;
                ParsekLog.Info(Tag, TestCommandEvaGroundScience.FormatStepMoveLine(
                    kerbal.vesselName, groundSciStepMoves, enhancers, eva != null, wasAnchored,
                    anchorReleased, bodies, terrain, setDownAlt, groundAlt, feetDepth, groundSource, guarded));
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"evagroundscience step threw: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        // Layer 15 ("Local Scenery"): the PQS terrain colliders, the layer the placement
        // preview's terrain ray hits (`hit=Kerbin Zp.../layer15`).
        private const int GroundColliderLayerMask = 1 << 15;

        /// <summary>How far below the kerbal's origin his lowest collider point is (his feet
        /// while he stands upright), NaN when no usable collider is found.</summary>
        private static double MeasureKerbalFeetDepth(Vessel kerbal)
        {
            if (kerbal == null || kerbal.mainBody == null) return double.NaN;
            Vector3d pos = kerbal.transform.position;
            Vector3d up = (pos - kerbal.mainBody.position).normalized;
            Vector3 probe = (Vector3)(pos - up * 10.0);
            double best = double.NaN;
            foreach (Part p in kerbal.parts)
            {
                if (p == null) continue;
                foreach (Collider col in p.GetComponentsInChildren<Collider>())
                {
                    if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                        continue;
                    MeshCollider mesh = col as MeshCollider;
                    if (mesh != null && !mesh.convex) continue;
                    Vector3 cp = col.ClosestPoint(probe);
                    double depth = Vector3d.Dot(pos - (Vector3d)cp, up);
                    if (double.IsNaN(best) || depth > best) best = depth;
                }
            }
            return best;
        }

        /// <summary>Altitude of the ground collider straight below (lat, lon), from a ray cast
        /// down from 30 m above the PQS height; NaN when nothing is hit.</summary>
        private static double RaycastGroundAltitude(CelestialBody body, double lat, double lon, double pqsTerrain)
        {
            if (body == null) return double.NaN;
            Vector3d origin = body.GetWorldSurfacePosition(lat, lon, pqsTerrain + 30.0);
            Vector3d up = (origin - body.position).normalized;
            RaycastHit hit;
            if (!Physics.Raycast((Vector3)origin, -(Vector3)up, out hit, 60f, GroundColliderLayerMask,
                    QueryTriggerInteraction.Ignore))
                return double.NaN;
            return body.GetAltitude(hit.point);
        }

        /// <summary>The kerbal's feet (lowest collider point) and origin heights above the
        /// ground collider straight below him; NaN when the ray finds no ground.</summary>
        private static void MeasureGroundClearance(Vessel kerbal, out double feetClearance, out double originClearance)
        {
            feetClearance = double.NaN;
            originClearance = double.NaN;
            if (kerbal == null || kerbal.mainBody == null) return;
            Vector3d pos = kerbal.transform.position;
            Vector3d up = (pos - kerbal.mainBody.position).normalized;
            RaycastHit hit;
            if (!Physics.Raycast((Vector3)(pos + up * 3.0), -(Vector3)up, out hit, 10f, GroundColliderLayerMask,
                    QueryTriggerInteraction.Ignore))
                return;
            originClearance = Vector3d.Dot(pos - (Vector3d)hit.point, up);
            double feetDepth = MeasureKerbalFeetDepth(kerbal);
            if (!double.IsNaN(feetDepth)) feetClearance = originClearance - feetDepth;
        }

        /// <summary>The kerbal's horizontal distance from the step's target spot.</summary>
        private double StepOffTarget(Vessel kerbal)
        {
            CelestialBody body = kerbal != null ? kerbal.mainBody : null;
            if (body == null) return double.NaN;
            Vector3d pos = kerbal.transform.position;
            Vector3d up = (pos - body.position).normalized;
            Vector3d target = body.GetWorldSurfacePosition(groundSciStepTargetLat, groundSciStepTargetLon,
                body.GetAltitude(pos));
            return Vector3d.Exclude(up, pos - target).magnitude;
        }

        private static string Fmt2(double v)
            => double.IsNaN(v) ? "nan" : v.ToString("F2", CultureInfo.InvariantCulture);

        private double StepHorizontalDistance(Vessel kerbal)
        {
            Vessel anchor = groundSciStepAnchor;
            if (kerbal == null || anchor == null || kerbal.mainBody == null) return double.NaN;
            Vector3d anchorPos = anchor.transform.position;
            Vector3d up = (anchorPos - kerbal.mainBody.position).normalized;
            return Vector3d.Exclude(up, (Vector3d)kerbal.transform.position - anchorPos).magnitude;
        }

        private void TryCompleteGroundStep(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaGroundScience");
            Vessel kerbal = groundSciKerbal;
            if (kerbal == null || groundSciStepAnchor == null)
            {
                FinishGroundScience("ERROR", null, "kerbal-lost", elapsed);
                return;
            }
            double horizontal = StepHorizontalDistance(kerbal);
            double offTarget = StepOffTarget(kerbal);
            bool landed = kerbal.Landed;
            KerbalEVA eva = kerbal.FindPartModuleImplementing<KerbalEVA>();
            if (eva != null && eva.OnALadder)
            {
                StepLadderLetGo(kerbal, eva, elapsed);
                return;
            }
            bool ragdoll = eva != null && eva.isRagdoll;
            if (eva != null && eva.fsm != null)
            {
                bool inRagdollState = eva.fsm.CurrentState == eva.st_ragdoll;
                double inState = eva.fsm.TimeAtCurrentState;
                if (TestCommandEvaGroundScience.ShouldRecoverFromRagdoll(
                        ragdoll, inRagdollState, landed, kerbal.srfSpeed, inState, groundSciStepRecovers))
                {
                    groundSciStepRecovers++;
                    groundSciSettledFrames = 0;
                    ParsekLog.Info(Tag, $"evagroundscience step ragdoll-recover kerbal={kerbal.vesselName} "
                        + $"recover={groundSciStepRecovers.ToString(CultureInfo.InvariantCulture)} "
                        + $"speed={Fmt2(kerbal.srfSpeed)} secondsInState={Fmt2(inState)} "
                        + $"offTarget={Fmt2(offTarget)} event=On_recover_start");
                    eva.fsm.RunEvent(eva.On_recover_start);
                    return;
                }
            }
            int framesSinceMove = groundSciStepLastMoveFrame < 0
                ? int.MaxValue : Time.frameCount - groundSciStepLastMoveFrame;
            MeasureGroundClearance(kerbal, out double feetClearance, out double originClearance);
            bool groundOk = TestCommandEvaGroundScience.IsGroundClearanceOk(feetClearance);
            if (!ragdoll
                && TestCommandEvaGroundScience.ShouldReapplyStep(
                    offTarget, landed && !groundOk, framesSinceMove, groundSciStepMoves))
            {
                ParsekLog.Info(Tag, $"evagroundscience step off-target kerbal={kerbal.vesselName} "
                    + $"offTarget={Fmt2(offTarget)} horizontal={Fmt2(horizontal)} landed={Bool(landed)} "
                    + $"feetClearance={Fmt2(feetClearance)} "
                    + $"moves={groundSciStepMoves.ToString(CultureInfo.InvariantCulture)}: moving again");
                if (!TryMoveKerbalToStepTarget(kerbal))
                    FinishGroundScience("ERROR", null, "step-threw", elapsed);
                return;
            }
            bool at = !double.IsNaN(offTarget) && offTarget <= TestCommandEvaGroundScience.StepToleranceMeters
                && groundOk;
            // Standing, not just landed: a ragdolled kerbal is landed but cannot place.
            bool standing = landed && !ragdoll;
            groundSciSettledFrames = standing && at ? groundSciSettledFrames + 1 : 0;
            GroundScienceCompletionDecision done = TestCommandEvaGroundScience.DecideStepCompletion(
                elapsed, budget, standing, offTarget, groundSciSettledFrames);
            if (done == GroundScienceCompletionDecision.StillWaiting) return;
            string h = Fmt2(horizontal);
            string off = Fmt2(offTarget);
            string moves = groundSciStepMoves.ToString(CultureInfo.InvariantCulture);
            ParsekLog.Info(Tag, TestCommandEvaGroundScience.FormatStepGroundLine(
                kerbal.vesselName, feetClearance, originClearance, groundSciStepGroundSource, groundOk));
            if (done == GroundScienceCompletionDecision.Timeout)
            {
                FinishGroundScience("ERROR", null, "step-timeout", elapsed,
                    $"landed={Bool(landed)} ragdoll={Bool(ragdoll)} horizontal={h} offTarget={off} moves={moves} "
                    + $"recovers={groundSciStepRecovers.ToString(CultureInfo.InvariantCulture)} situation={kerbal.situation}");
                return;
            }
            ParsekLog.Info(Tag, $"evagroundscience step complete kerbal={kerbal.vesselName} "
                + $"anchor={groundSciStepAnchor.vesselName} horizontal={h} situation={kerbal.situation} "
                + $"offTarget={off} moves={moves}");
            FinishGroundScience("OK", TestCommandEvaGroundScience.BuildCompletePayload(
                EvaGroundScienceAction.Step, groundSciPart, 0u, groundSciStepAnchor.persistentId,
                -1, 0, double.IsNaN(horizontal) ? 0 : horizontal), null, elapsed);
        }

        /// <summary>
        /// A step that starts with the kerbal on a ladder (EvaExit release=false from a tall
        /// craft, where a let-go from the hatch is a long fall): fire stock's On_ladderLetGo
        /// once he is in a state that registers it (the EvaExit release decision, reused),
        /// and let the next poll make the move while he has barely started to fall.
        /// </summary>
        private void StepLadderLetGo(Vessel kerbal, KerbalEVA eva, double elapsed)
        {
            bool receptive = IsLadderLetGoReceptiveState(eva, out string stateName);
            TestCommandEvaExit.LadderReleaseAction action = TestCommandEvaExit.DecideLadderRelease(
                true, receptive, groundSciStepLadderAttempts, TestCommandEvaExit.LadderReleaseMaxFires);
            if (action == TestCommandEvaExit.LadderReleaseAction.WaitForReceptiveState)
            {
                ParsekLog.VerboseRateLimited(Tag, "evagroundscience-step-ladder-wait",
                    $"evagroundscience step ladder wait kerbal={kerbal.vesselName} fsm={stateName}");
                return;
            }
            if (action == TestCommandEvaExit.LadderReleaseAction.ExhaustedStillOnLadder)
            {
                FinishGroundScience("ERROR", null, "step-on-ladder", elapsed,
                    $"attempts={groundSciStepLadderAttempts.ToString(CultureInfo.InvariantCulture)} fsm={stateName}");
                return;
            }
            if (action != TestCommandEvaExit.LadderReleaseAction.Fire) return;
            groundSciStepLadderAttempts++;
            eva.fsm.RunEvent(eva.On_ladderLetGo);
            ParsekLog.Info(Tag, $"evagroundscience step ladder let-go kerbal={kerbal.vesselName} "
                + $"attempt={groundSciStepLadderAttempts.ToString(CultureInfo.InvariantCulture)} "
                + $"fsm={stateName}->{FsmStateName(eva)} stillOnLadder={Bool(eva.OnALadder)}");
        }

        private void StartGroundTake(Vessel active, ModuleInventoryPart inv, string part, string fromKerbal)
        {
            // Every loaded container slot storing the part, with the kerbal's distance to
            // the container's part (the nearest point of its colliders when it has any,
            // so a tall part is measured to its surface rather than its origin). With from=,
            // only that other EVA kerbal's own inventory.
            var containers = new List<ModuleInventoryPart>();
            var candidates = new List<GroundTakeCandidate>();
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.parts == null) continue;
                string evaCrew = v.isEVA ? GetEvaKerbalName(v) : null;
                if (!TestCommandEvaGroundScience.IsTakeSourceVessel(v == active, v.isEVA, evaCrew, fromKerbal))
                    continue;
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null) continue;
                    ModuleInventoryPart src = p.FindModuleImplementing<ModuleInventoryPart>();
                    if (src == null || src.storedParts == null) continue;
                    double d = DistanceToPart(p, active.transform.position);
                    int containerIndex = containers.Count;
                    containers.Add(src);
                    foreach (var kv in InventorySlotNames(src))
                        candidates.Add(new GroundTakeCandidate
                        {
                            ContainerIndex = containerIndex,
                            Slot = kv.Key,
                            PartName = kv.Value,
                            DistanceMeters = d,
                        });
                }
            }
            double reach = GameSettings.EVA_INVENTORY_RANGE;
            GroundTakeSourceChoice choice = TestCommandEvaGroundScience.ChooseTakeSource(candidates, part, reach);
            if (choice.Decision == GroundTakeSourceDecision.NotStored)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=not-stored-nearby part={part} "
                    + $"containers={containers.Count} from={(string.IsNullOrEmpty(fromKerbal) ? "<any>" : fromKerbal)}");
                SetExecResult("REJECTED", null, "not-stored-nearby");
                return;
            }
            if (choice.Decision == GroundTakeSourceDecision.OutOfRange)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=out-of-range part={part} "
                    + $"distance={choice.NearestDistanceMeters.ToString("F2", CultureInfo.InvariantCulture)} "
                    + $"range={reach.ToString("F2", CultureInfo.InvariantCulture)}");
                SetExecResult("REJECTED", null, "out-of-range");
                return;
            }
            ModuleInventoryPart source = containers[choice.Candidate.ContainerIndex];
            int sourceSlot = choice.Candidate.Slot;
            int destSlot = inv.FirstEmptySlot();
            if (destSlot < 0)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=inventory-full part={part} "
                    + $"inventory={DescribeInventory(inv)}");
                SetExecResult("REJECTED", null, "inventory-full");
                return;
            }
            AvailablePart info = PartLoader.getPartInfoByName(part);
            string capacityLimit = "no-prefab";
            if (info != null && info.partPrefab != null)
            {
                ModuleCargoPart cargo = info.partPrefab.FindModuleImplementing<ModuleCargoPart>();
                capacityLimit = TestCommandEvaGroundScience.DecideTakeCapacity(
                    cargo != null ? cargo.packedVolume : -1f, inv.volumeCapacity, inv.packedVolumeLimit,
                    inv.GetPartMass(info.partPrefab), inv.massCapacity, inv.massLimit,
                    CheatOptions.IgnoreKerbalInventoryLimits && inv.part != null && inv.part.isKerbalEVA());
            }
            if (capacityLimit != null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=over-capacity limit={capacityLimit} part={part} "
                    + $"inventory={DescribeInventory(inv)} "
                    + $"volume={inv.volumeCapacity.ToString("F2", CultureInfo.InvariantCulture)}/{inv.packedVolumeLimit.ToString("F2", CultureInfo.InvariantCulture)} "
                    + $"mass={inv.massCapacity.ToString("F4", CultureInfo.InvariantCulture)}/{inv.massLimit.ToString("F4", CultureInfo.InvariantCulture)}");
                SetExecResult("REJECTED", null, "over-capacity");
                return;
            }
            StoredPart stored = source.storedParts.ContainsKey(sourceSlot) ? source.storedParts[sourceSlot] : null;
            if (stored == null || stored.snapshot == null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=no-stored-snapshot part={part} slot={sourceSlot}");
                SetExecResult("REJECTED", null, "no-stored-snapshot");
                return;
            }

            groundSciSlot = destSlot;
            groundSciTakeSource = source;
            groundSciTakeSourceSlot = sourceSlot;
            groundSciDistance = choice.Candidate.DistanceMeters;
            groundSciTarget = source.part != null ? source.part.vessel : null;
            groundSciTargetVesselPid = groundSciTarget != null ? groundSciTarget.persistentId : 0u;
            ProtoPartSnapshot snapshot = stored.snapshot;
            groundSciTargetPartPid = snapshot.persistentId;
            string sourceName = groundSciTarget != null ? groundSciTarget.vesselName : "<none>";
            string sourcePart = source.part != null && source.part.partInfo != null ? source.part.partInfo.name : "<none>";
            ParsekLog.Info(Tag, $"evagroundscience take start kerbal={active.vesselName} part={part} "
                + $"source={sourceName} sourcePart={sourcePart} sourceSlot={sourceSlot} "
                + $"sourceInventory={DescribeInventory(source)} kerbalSlot={destSlot} "
                + $"inventory={DescribeInventory(inv)} "
                + $"distance={groundSciDistance.ToString("F2", CultureInfo.InvariantCulture)} "
                + $"range={reach.ToString("F2", CultureInfo.InvariantCulture)}");
            try
            {
                // Stock's drag order: the source slot is emptied when the part is picked
                // up, then the held part is stored into the clicked destination slot.
                source.ClearPartAtSlot(sourceSlot);
                if (!inv.StoreCargoPartAtSlot(snapshot, destSlot))
                {
                    // Put it back rather than lose it; the refusal is the verdict.
                    source.StoreCargoPartAtSlot(snapshot, sourceSlot);
                    ParsekLog.Warn(Tag, $"evagroundscience refused reason=take-store-refused part={part} "
                        + $"kerbalSlot={destSlot} inventory={DescribeInventory(inv)}");
                    SetExecResult("REJECTED", null, "take-store-refused");
                    return;
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"evagroundscience take threw: {ex.GetType().Name}: {ex.Message}");
                SetExecResult("ERROR", null, "take-threw");
                return;
            }
            SetExecResult(PendingVerdict, null, null);
        }

        private static string GetEvaKerbalName(Vessel evaVessel)
        {
            List<ProtoCrewMember> crew = evaVessel != null ? evaVessel.GetVesselCrew() : null;
            return crew != null && crew.Count > 0 && crew[0] != null ? crew[0].name : null;
        }

        private static double DistanceToPart(Part p, Vector3 from)
        {
            double best = Vector3d.Distance(p.transform.position, from);
            Collider[] colliders = p.GetComponentsInChildren<Collider>(false);
            if (colliders == null) return best;
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider c = colliders[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                // Part transforms nest (a child part hangs under its parent's transform),
                // so keep only this part's own colliders, never its children's.
                if (c.GetComponentInParent<Part>() != p) continue;
                double d = Vector3d.Distance(c.ClosestPoint(from), from);
                if (d < best) best = d;
            }
            return best;
        }

        private void TryCompleteGroundTake(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaGroundScience");
            ModuleInventoryPart inv = groundSciInventory;
            ModuleInventoryPart src = groundSciTakeSource;
            bool holds = inv != null && TestCommandEvaGroundScience.FindSlotHolding(
                InventorySlotNames(inv), groundSciPart) >= 0;
            bool cleared = src == null || src.IsSlotEmpty(groundSciTakeSourceSlot);
            groundSciSettledFrames = holds && cleared ? groundSciSettledFrames + 1 : 0;
            GroundScienceCompletionDecision done = TestCommandEvaGroundScience.DecideTakeCompletion(
                elapsed, budget, holds, cleared, groundSciSettledFrames);
            if (done == GroundScienceCompletionDecision.StillWaiting) return;
            if (done == GroundScienceCompletionDecision.Timeout)
            {
                FinishGroundScience("ERROR", null, "take-timeout", elapsed,
                    $"kerbalHoldsPart={Bool(holds)} sourceSlotCleared={Bool(cleared)} "
                    + $"inventory={(inv != null ? DescribeInventory(inv) : "<none>")}");
                return;
            }
            ParsekLog.Info(Tag, $"evagroundscience take complete part={groundSciPart} "
                + $"partPid={groundSciTargetPartPid} sourceVesselPid={groundSciTargetVesselPid} "
                + $"kerbalSlot={groundSciSlot} inventory={DescribeInventory(inv)} "
                + $"sourceInventory={(src != null ? DescribeInventory(src) : "<none>")}");
            FinishGroundScience("OK", TestCommandEvaGroundScience.BuildCompletePayload(
                EvaGroundScienceAction.Take, groundSciPart, groundSciTargetPartPid, groundSciTargetVesselPid,
                groundSciSlot, 0, groundSciDistance), null, elapsed);
        }

        private void StartGroundPlace(Vessel active, ModuleInventoryPart inv, string part)
        {
            int slot = TestCommandEvaGroundScience.FindSlotHolding(InventorySlotNames(inv), part);
            if (slot < 0)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=part-not-in-inventory part={part} "
                    + $"inventory={DescribeInventory(inv)}");
                SetExecResult("REJECTED", null, "part-not-in-inventory");
                return;
            }
            // InventoryItemCanBeDeployed is stock's own test (a stored ground-deployable and
            // no preview already up); a part that fails it is never deployable from this
            // slot, so this is a stable refusal rather than a wait.
            if (!inv.InventoryItemCanBeDeployed(slot))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=not-deployable part={part} slot={slot}");
                SetExecResult("REJECTED", null, "not-deployable");
                return;
            }
            groundSciSlot = slot;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null) groundSciPreExistingVessels.Add(v.persistentId);
            ParsekLog.Info(Tag, $"evagroundscience place start kerbal={active.vesselName} part={part} "
                + $"slot={slot} inventory={DescribeInventory(inv)}");
            SetExecResult(PendingVerdict, null, null);
        }

        private void StartGroundPickup(Vessel active, ModuleInventoryPart inv, string part)
        {
            Part target = null;
            ModuleGroundPart targetModule = null;
            double best = double.MaxValue;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v == active || v.parts == null) continue;
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p.partInfo == null || p.partInfo.name != part) continue;
                    ModuleGroundPart m = p.FindModuleImplementing<ModuleGroundPart>();
                    if (m == null) continue;
                    double d = Vector3d.Distance(p.transform.position, active.transform.position);
                    if (d < best)
                    {
                        best = d;
                        target = p;
                        targetModule = m;
                    }
                }
            }
            if (target == null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=no-ground-part part={part}");
                SetExecResult("REJECTED", null, "no-ground-part");
                return;
            }
            BaseEvent retrieve = targetModule.Events != null ? targetModule.Events["RetrievePart"] : null;
            if (retrieve == null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=no-retrieve-event part={part}");
                SetExecResult("REJECTED", null, "no-retrieve-event");
                return;
            }
            // The two conditions stock's own UpdateModuleUI shows the Pick Up button on (an
            // EVA kerbal with a free inventory slot) plus the event's unfocused range, which
            // is what stands between a player and the button.
            if (best > retrieve.unfocusedRange)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=out-of-range part={part} "
                    + $"distance={best.ToString("F2", CultureInfo.InvariantCulture)} "
                    + $"range={retrieve.unfocusedRange.ToString("F2", CultureInfo.InvariantCulture)}");
                SetExecResult("REJECTED", null, "out-of-range");
                return;
            }
            if (inv.FirstEmptySlot() < 0)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=inventory-full part={part} "
                    + $"inventory={DescribeInventory(inv)}");
                SetExecResult("REJECTED", null, "inventory-full");
                return;
            }

            groundSciTarget = target.vessel;
            groundSciTargetPartPid = target.persistentId;
            groundSciTargetVesselPid = target.vessel != null ? target.vessel.persistentId : 0u;
            groundSciDistance = best;
            ParsekLog.Info(Tag, $"evagroundscience pickup start kerbal={active.vesselName} part={part} "
                + $"partPid={groundSciTargetPartPid} vesselPid={groundSciTargetVesselPid} "
                + $"distance={best.ToString("F2", CultureInfo.InvariantCulture)}");
            try
            {
                retrieve.Invoke();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"evagroundscience pickup threw: {ex.GetType().Name}: {ex.Message}");
                SetExecResult("ERROR", null, "pickup-threw");
                return;
            }
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteEvaGroundScience(double now)
        {
            if (groundSciAction == EvaGroundScienceAction.Attach
                || groundSciAction == EvaGroundScienceAction.Detach
                || groundSciAction == EvaGroundScienceAction.Swap)
                TryCompleteConstruction(now);
            else if (groundSciAction == EvaGroundScienceAction.Place)
                TryCompleteGroundPlace(now);
            else if (groundSciAction == EvaGroundScienceAction.Take)
                TryCompleteGroundTake(now);
            else if (groundSciAction == EvaGroundScienceAction.Step)
                TryCompleteGroundStep(now);
            else
                TryCompleteGroundPickup(now);
        }

        private void TryCompleteGroundPlace(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaGroundScience");
            ModuleInventoryPart inv = groundSciInventory;
            Vessel kerbal = groundSciKerbal;
            if (inv == null || kerbal == null)
            {
                FinishGroundScience("ERROR", null, "kerbal-lost", elapsed);
                return;
            }

            HoldKerbalHeadingIfDrifted(kerbal);

            // Phase A: the slot click, once the kerbal can place (AbleToPlaceParts is stock's
            // own gate: EVA, landed, active, no preview up). Also wait for the inventory UI
            // controller, which DeployInventoryItem touches first.
            if (!groundSciDeployCalled)
            {
                KerbalEVA evaCtl = kerbal.FindPartModuleImplementing<KerbalEVA>();
                bool able = inv.AbleToPlaceParts;
                bool uiReady = UIPartActionControllerInventory.Instance != null;
                bool standing = evaCtl != null && !evaCtl.isRagdoll && !evaCtl.OnALadder;
                if (able && uiReady && standing && groundSciFaceAway && groundSciTurnFrame < 0)
                {
                    TurnKerbalAwayFromNearestVessel(kerbal, 0);
                    groundSciTurnFrame = Time.frameCount;
                    return;
                }
                // A player places from the kerbal's OPEN inventory window (the slot icon is
                // a PAW control), and stock relies on it: the placement cooldown's end calls
                // grid.pawInventory.ResetPlacePartIcons with no null check. Open the kerbal's
                // part window the way a right-click does and wait for its inventory control.
                bool pawReady = InventoryPawReady(inv);
                if (able && uiReady && standing && !pawReady)
                {
                    if (!groundSciOpenedPaw && UIPartActionController.Instance != null)
                    {
                        UIPartActionController.Instance.SpawnPartActionWindow(kerbal.rootPart);
                        groundSciOpenedPaw = true;
                        ParsekLog.Info(Tag, "evagroundscience place opened kerbal part window");
                    }
                    if (elapsed >= budget)
                        FinishGroundScience("ERROR", null, "inventory-window-timeout", elapsed);
                    return;
                }
                bool turnSettled = groundSciTurnFrame < 0
                    || Time.frameCount - groundSciTurnFrame >= TestCommandEvaGroundScience.SettleFrames;
                if (able && uiReady && standing && turnSettled)
                {
                    inv.DeployInventoryItem(groundSciSlot);
                    groundSciDeployCalled = true;
                    groundSciDeployFrame = Time.frameCount;
                    ParsekLog.Info(Tag, $"evagroundscience place slot clicked part={groundSciPart} slot={groundSciSlot}");
                }
                else if (elapsed >= budget)
                {
                    FinishGroundScience("ERROR", null, "place-gate-timeout", elapsed,
                        $"able={Bool(able)} uiReady={Bool(uiReady)} standing={Bool(standing)} "
                        + $"situation={kerbal.situation}");
                }
                else
                {
                    ParsekLog.VerboseRateLimited(Tag, "evagroundscience-place-gate",
                        $"evagroundscience place gate wait able={Bool(able)} uiReady={Bool(uiReady)} "
                        + $"standing={Bool(standing)} situation={kerbal.situation}");
                }
                return;
            }

            // Phase B: the preview, then the confirm key.
            Part preview = InvSelectedPartField != null ? InvSelectedPartField.GetValue(inv) as Part : null;
            bool previewUp = preview != null;
            if (!groundSciPreviewGone)
            {
                if (previewUp) groundSciPreviewSeen = true;
                if (!previewUp && groundSciPreviewSeen)
                {
                    groundSciPreviewGone = true;
                    EvaJumpKeyPressInjection.Remove();
                    ParsekLog.Info(Tag, $"evagroundscience place confirmed part={groundSciPart} "
                        + $"presses={groundSciPresses} answered={EvaJumpKeyPressInjection.AnsweredCount}");
                }
                else if (!previewUp && Time.frameCount - groundSciDeployFrame > 120)
                {
                    // CreatePartObject aborts before building the preview when
                    // KerbalEVA.SetPartPlacementMode refuses (ragdoll, ladder, not landed).
                    FinishGroundScience("ERROR", null, "placement-mode-refused", elapsed);
                    return;
                }
                else if (previewUp)
                {
                    bool built = InvPartFullyCreatedField != null && InvPartFullyCreatedField.GetValue(inv) is bool b && b;
                    bool onTerrain = InvOnTerrainField != null && InvOnTerrainField.GetValue(inv) is bool t && t;
                    bool insideCap = InvInsideCapField != null && InvInsideCapField.GetValue(inv) is bool c && c;
                    int collisions = preview.currentCollisions != null ? preview.currentCollisions.Count : 0;
                    bool placeable = onTerrain && insideCap && collisions == 0;
                    int sincePress = groundSciLastPressFrame < 0 ? int.MaxValue : Time.frameCount - groundSciLastPressFrame;
                    GroundPlaceConfirmDecision d = TestCommandEvaGroundScience.DecideConfirm(
                        true, built, placeable, groundSciPresses, sincePress);
                    string diag = $"built={Bool(built)} onTerrain={Bool(onTerrain)} insideCap={Bool(insideCap)} "
                        + $"collisions={collisions} presses={groundSciPresses} hit={DescribeTerrainHit(inv)} "
                        + $"answered={EvaJumpKeyPressInjection.AnsweredCount} reTurns={groundSciReTurns} "
                        + $"holds={groundSciHeadingHolds} drift={FormatDrift(KerbalHeadingDriftDegrees(kerbal))}";
                    int sinceTurn = groundSciTurnFrame < 0 ? int.MaxValue : Time.frameCount - groundSciTurnFrame;
                    if (TestCommandEvaGroundScience.ShouldReTurn(
                            groundSciFaceAway, built, placeable, groundSciPresses, sinceTurn, sincePress,
                            groundSciReTurns))
                    {
                        groundSciReTurns++;
                        ParsekLog.Info(Tag, $"evagroundscience faceaway re-turn n={groundSciReTurns} " + diag);
                        TurnKerbalAwayFromNearestVessel(kerbal, groundSciReTurns);
                        groundSciTurnFrame = Time.frameCount;
                        return;
                    }
                    if (d == GroundPlaceConfirmDecision.Press)
                    {
                        if (double.IsNaN(groundSciPreviewUpAt)) groundSciPreviewUpAt = now;
                        if (TestCommandEvaGroundScience.ShouldHoldPreview(
                                groundSciHoldSeconds, groundSciPresses, now - groundSciPreviewUpAt))
                        {
                            ParsekLog.VerboseRateLimited(Tag, "evagroundscience-place-hold",
                                "evagroundscience place holding preview "
                                + (now - groundSciPreviewUpAt).ToString("F2", CultureInfo.InvariantCulture) + "/"
                                + groundSciHoldSeconds.ToString("F2", CultureInfo.InvariantCulture) + " s " + diag, 1.0);
                            return;
                        }
                        if (groundSciEndHeld)
                        {
                            // The placement stays open: stock keeps the part in its slot until
                            // the confirm, and the kerbal keeps holding the preview.
                            ParsekLog.Info(Tag, TestCommandEvaGroundScience.FormatPlaceHeld(
                                groundSciPart, groundSciSlot, now - groundSciPreviewUpAt, DescribeInventory(inv)));
                            FinishGroundScience("OK", TestCommandEvaGroundScience.BuildCompletePayload(
                                EvaGroundScienceAction.Place, groundSciPart, preview.persistentId, 0,
                                groundSciSlot, 0,
                                Vector3d.Distance(preview.transform.position, kerbal.transform.position)),
                                null, elapsed);
                            return;
                        }
                        if (!EvaJumpKeyPressInjection.Install())
                        {
                            inv.CancelPartPlacementMode();
                            FinishGroundScience("ERROR", null, "key-injection-unavailable", elapsed);
                            return;
                        }
                        EvaJumpKeyPressInjection.ArmedFrame = Time.frameCount + 1;
                        groundSciPresses++;
                        groundSciLastPressFrame = Time.frameCount;
                        ParsekLog.Info(Tag, $"evagroundscience place press n={groundSciPresses} "
                            + $"frame={EvaJumpKeyPressInjection.ArmedFrame} {diag}");
                        return;
                    }
                    if (d == GroundPlaceConfirmDecision.GiveUp || elapsed >= budget)
                    {
                        inv.CancelPartPlacementMode();
                        FinishGroundScience("ERROR", null,
                            d == GroundPlaceConfirmDecision.GiveUp ? "placement-not-accepted" : "placement-timeout",
                            elapsed, diag);
                        return;
                    }
                    ParsekLog.VerboseRateLimited(Tag, "evagroundscience-place-preview",
                        "evagroundscience place preview wait " + diag);
                    return;
                }
                if (!groundSciPreviewGone)
                {
                    if (elapsed >= budget)
                        FinishGroundScience("ERROR", null, "preview-timeout", elapsed);
                    return;
                }
            }

            // Phase C: the stock-built ground vessel.
            Vessel placed = null;
            Part placedPart = null;
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || groundSciPreExistingVessels.Contains(v.persistentId) || v.parts == null) continue;
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p != null && p.partInfo != null && p.partInfo.name == groundSciPart)
                    {
                        placed = v;
                        placedPart = p;
                        break;
                    }
                }
                if (placed != null) break;
            }
            bool loaded = placed != null && placed.loaded && !placed.packed;
            bool slotCleared = inv.IsSlotEmpty(groundSciSlot);
            groundSciSettledFrames = loaded && slotCleared ? groundSciSettledFrames + 1 : 0;
            GroundScienceCompletionDecision done = TestCommandEvaGroundScience.DecidePlaceCompletion(
                elapsed, budget, groundSciPreviewGone, slotCleared, loaded, groundSciSettledFrames);
            if (done == GroundScienceCompletionDecision.StillWaiting) return;
            if (done == GroundScienceCompletionDecision.Timeout)
            {
                FinishGroundScience("ERROR", null, "placed-vessel-timeout", elapsed,
                    $"found={Bool(placed != null)} loaded={Bool(loaded)} slotCleared={Bool(slotCleared)}");
                return;
            }
            double dist = Vector3d.Distance(placedPart.transform.position, kerbal.transform.position);
            ParsekLog.Info(Tag, $"evagroundscience place complete part={groundSciPart} partPid={placedPart.persistentId} "
                + $"vesselPid={placed.persistentId} vessel={placed.vesselName} type={placed.vesselType} "
                + $"distance={dist.ToString("F2", CultureInfo.InvariantCulture)}");
            FinishGroundScience("OK", TestCommandEvaGroundScience.BuildCompletePayload(
                EvaGroundScienceAction.Place, groundSciPart, placedPart.persistentId, placed.persistentId,
                groundSciSlot, groundSciPresses, dist), null, elapsed);
        }

        private void TryCompleteGroundPickup(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaGroundScience");
            ModuleInventoryPart inv = groundSciInventory;
            // A killed vessel reads Unity-null here.
            bool vesselGone = groundSciTarget == null || !FlightGlobals.Vessels.Contains(groundSciTarget);
            int slot = inv != null ? TestCommandEvaGroundScience.FindSlotHolding(InventorySlotNames(inv), groundSciPart) : -1;
            bool holds = slot >= 0;
            groundSciSettledFrames = vesselGone && holds ? groundSciSettledFrames + 1 : 0;
            GroundScienceCompletionDecision done = TestCommandEvaGroundScience.DecidePickupCompletion(
                elapsed, budget, vesselGone, holds, groundSciSettledFrames);
            if (done == GroundScienceCompletionDecision.StillWaiting) return;
            if (done == GroundScienceCompletionDecision.Timeout)
            {
                FinishGroundScience("ERROR", null, "pickup-timeout", elapsed,
                    $"vesselGone={Bool(vesselGone)} inventoryHoldsPart={Bool(holds)} "
                    + $"inventory={(inv != null ? DescribeInventory(inv) : "<none>")}");
                return;
            }
            ParsekLog.Info(Tag, $"evagroundscience pickup complete part={groundSciPart} partPid={groundSciTargetPartPid} "
                + $"vesselPid={groundSciTargetVesselPid} slot={slot}");
            FinishGroundScience("OK", TestCommandEvaGroundScience.BuildCompletePayload(
                EvaGroundScienceAction.Pickup, groundSciPart, groundSciTargetPartPid, groundSciTargetVesselPid,
                slot, 0, groundSciDistance), null, elapsed);
        }

        private static bool InventoryPawReady(ModuleInventoryPart inv)
        {
            UI_Grid grid = InvGridField != null ? InvGridField.GetValue(inv) as UI_Grid : null;
            return grid != null && grid.pawInventory != null;
        }

        private void FinishGroundScience(string verdict, List<KeyValuePair<string, string>> payload,
            string msg, double elapsed, string diag = null)
        {
            // The part window this verb opened stays open, as a player's would: stock's
            // placement cooldown reads it about a second after the placement.
            EvaJumpKeyPressInjection.Remove();
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            if (verdict != "OK")
            {
                if (msg != null && msg.EndsWith("timeout", StringComparison.Ordinal))
                    TestCommandDiagnostics.Timeout(id, verb, elapsed, msg);
                ParsekLog.Error(Tag, $"evagroundscience failed reason={msg} part={groundSciPart} "
                    + $"elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s {diag ?? string.Empty}");
            }
            EmitExecutedTerminal(id, seq, verb, verdict, payload, msg, dequeueHead: true);
        }

        // The player's own move before placing next to a hull: turn the kerbal. Stock puts
        // the preview straight ahead of the kerbal (vesselTransform.forward * spawnDistance)
        // and refuses a spot whose terrain raycast lands on a vessel collider, and a kerbal
        // just off a ladder is facing the hull it climbed. The turn is about the local up
        // axis only, away from the nearest other loaded vessel, fanned out by the pure
        // offset ladder on later turns. The chosen heading is remembered and held by
        // HoldKerbalHeadingIfDrifted, because the turned kerbal does NOT keep it.
        private void TurnKerbalAwayFromNearestVessel(Vessel kerbal, int turnIndex)
        {
            Vessel nearest = null;
            double best = double.MaxValue;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v == kerbal) continue;
                double d = Vector3d.Distance(v.transform.position, kerbal.transform.position);
                if (d < best) { best = d; nearest = v; }
            }
            if (nearest == null)
            {
                ParsekLog.Info(Tag, "evagroundscience faceaway skipped reason=no-other-vessel");
                return;
            }
            Vector3 up = (kerbal.transform.position - kerbal.mainBody.position).normalized;
            Vector3 away = Vector3.ProjectOnPlane(kerbal.transform.position - nearest.transform.position, up);
            if (away.sqrMagnitude < 1e-4f)
            {
                ParsekLog.Info(Tag, "evagroundscience faceaway skipped reason=directly-above");
                return;
            }
            double offset = TestCommandEvaGroundScience.TurnOffsetDegrees(turnIndex);
            Vector3 heading = Quaternion.AngleAxis((float)offset, up) * away.normalized;
            Vector3 before = kerbal.transform.forward;
            ApplyKerbalHeading(kerbal, heading, up);
            groundSciHeadingBodyLocal = kerbal.mainBody.bodyTransform.InverseTransformDirection(heading);
            groundSciHeadingChosen = true;
            ParsekLog.Info(Tag, $"evagroundscience faceaway turned from={nearest.vesselName} "
                + $"distance={best.ToString("F2", CultureInfo.InvariantCulture)} "
                + $"angle={Vector3.Angle(before, heading).ToString("F1", CultureInfo.InvariantCulture)} "
                + $"offset={offset.ToString("F0", CultureInfo.InvariantCulture)} turn={turnIndex}");
        }

        // Yaw the kerbal to face `heading` about `up`. Vessel.SetRotation writes the part
        // transforms only; the rigidbody pose is written too and the spin zeroed, so the
        // next physics step starts from the new heading instead of the old one.
        private static void ApplyKerbalHeading(Vessel kerbal, Vector3 heading, Vector3 up)
        {
            Quaternion delta = Quaternion.LookRotation(heading, up)
                * Quaternion.Inverse(Quaternion.LookRotation(kerbal.transform.forward, kerbal.transform.up));
            kerbal.SetRotation(delta * kerbal.transform.rotation);
            if (kerbal.parts == null) return;
            for (int i = 0; i < kerbal.parts.Count; i++)
            {
                Part p = kerbal.parts[i];
                if (p == null || p.rb == null) continue;
                p.rb.rotation = p.transform.rotation;
                p.rb.angularVelocity = Vector3.zero;
            }
        }

        // Degrees between the kerbal's forward (projected onto the local horizontal) and
        // the chosen face-away heading; -1 when no heading was chosen.
        private double KerbalHeadingDriftDegrees(Vessel kerbal)
        {
            if (!groundSciHeadingChosen || kerbal == null || kerbal.mainBody == null) return -1.0;
            Vector3 up = (kerbal.transform.position - kerbal.mainBody.position).normalized;
            Vector3 heading = kerbal.mainBody.bodyTransform.TransformDirection(groundSciHeadingBodyLocal);
            Vector3 fwd = Vector3.ProjectOnPlane(kerbal.transform.forward, up);
            if (fwd.sqrMagnitude < 1e-6f) return 180.0;
            return Vector3.Angle(fwd, Vector3.ProjectOnPlane(heading, up));
        }

        private void HoldKerbalHeadingIfDrifted(Vessel kerbal)
        {
            double drift = KerbalHeadingDriftDegrees(kerbal);
            if (!TestCommandEvaGroundScience.ShouldHoldHeading(
                    groundSciFaceAway, groundSciHeadingChosen, groundSciPreviewGone, drift, groundSciHeadingHolds))
                return;
            Vector3 up = (kerbal.transform.position - kerbal.mainBody.position).normalized;
            Vector3 heading = Vector3.ProjectOnPlane(
                kerbal.mainBody.bodyTransform.TransformDirection(groundSciHeadingBodyLocal), up);
            if (heading.sqrMagnitude < 1e-6f) return;
            ApplyKerbalHeading(kerbal, heading.normalized, up);
            groundSciHeadingHolds++;
            string line = $"evagroundscience faceaway hold n={groundSciHeadingHolds} drift={FormatDrift(drift)} "
                + $"presses={groundSciPresses} reTurns={groundSciReTurns}";
            if (groundSciHeadingHolds == 1)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.VerboseRateLimited(Tag, "evagroundscience-faceaway-hold", line);
            if (groundSciHeadingHolds == TestCommandEvaGroundScience.MaxHeadingHolds)
                ParsekLog.Info(Tag, $"evagroundscience faceaway hold cap reached holds={groundSciHeadingHolds}");
        }

        private static string FormatDrift(double drift)
            => drift < 0 ? "none" : drift.ToString("F1", CultureInfo.InvariantCulture);

        // What the preview's terrain ray hit: stock only accepts a layer-15 collider that is
        // not a ROC, so a hull hit names the part that blocks the spot.
        private static string DescribeTerrainHit(ModuleInventoryPart inv)
        {
            if (InvTerrainHitField == null || inv == null) return "unavailable";
            object boxed = InvTerrainHitField.GetValue(inv);
            if (!(boxed is RaycastHit hit) || hit.collider == null) return "none";
            return $"{hit.collider.gameObject.name}/layer{hit.collider.gameObject.layer}";
        }

        private static List<KeyValuePair<int, string>> InventorySlotNames(ModuleInventoryPart inv)
        {
            var slots = new List<KeyValuePair<int, string>>();
            if (inv == null || inv.storedParts == null) return slots;
            for (int slot = 0; slot < inv.InventorySlots; slot++)
            {
                if (!inv.storedParts.ContainsKey(slot)) continue;
                StoredPart sp = inv.storedParts[slot];
                if (sp == null || sp.IsEmpty) continue;
                slots.Add(new KeyValuePair<int, string>(slot, sp.partName));
            }
            return slots;
        }

        private static string DescribeInventory(ModuleInventoryPart inv)
        {
            var parts = new List<string>();
            foreach (var kv in InventorySlotNames(inv))
                parts.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + ":" + kv.Value);
            return parts.Count == 0 ? "<empty>" : string.Join(",", parts.ToArray());
        }
    }
}
