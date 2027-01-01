using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the two-phase <c>EvaMove</c> verb; the contract is on
    /// <see cref="TestCommandEvaMove"/>. It deploys the jetpack through stock's own
    /// <c>KerbalEVA.ToggleJetpack()</c> when needed, arms <see cref="EvaMoveInputPatch"/> with
    /// the direction frozen in world space, and the completion releases the input at the
    /// step's end UT, presses the stow when asked and answers once the scene settles.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // The move in progress. Only one can exist: the two-phase head holds the FIFO.
        private Vessel evaMoveVessel;
        private KerbalEVA evaMoveKerbal;
        private string evaMoveKerbalName;
        private uint evaMovePid;
        private TestCommandEvaMove.Args evaMoveArgs;
        private EvaMovePhase evaMovePhase;
        private double evaMoveStartUT;
        private double evaMoveEndUT;
        private double evaMoveReleasedUT;
        private Vector3d evaMoveStartBodyRel;
        private bool evaMoveEffectSeen;
        private int evaMoveStowFires;
        private int evaMovePollsSinceStow;
        private Vessel evaMoveRef;
        private uint evaMoveRefPid;
        private double evaMoveRefDistStart;
        // The ship whose hull he stands on, the frame his move is measured in; null off a hull.
        private Vessel evaMoveHull;
        private bool evaMoveFlagNamed;
        // mode=hull / hold: the boots are off and he is put on the hull as soon as he floats.
        private bool evaMovePutPending;
        private int evaMovePuts;
        private double evaMovePutUT;
        private double evaMoveHeldSinceUT = double.NaN;

        private void EvaMoveImpl(ParsedCommand cmd)
        {
            ResetEvaMoveState();
            string argReason = TestCommandEvaMove.TryParseArgs(
                ArgOrNull(cmd, TestCommandEvaMove.ModeKey), ArgOrNull(cmd, TestCommandEvaMove.DirKey),
                ArgOrNull(cmd, TestCommandEvaMove.SecondsKey), ArgOrNull(cmd, TestCommandEvaMove.StowKey),
                out TestCommandEvaMove.Args args)
                ?? TestCommandEvaMove.TryParseLamp(ArgOrNull(cmd, TestCommandEvaMove.LampKey), out args.Lamp)
                ?? TestCommandEvaMove.TryParseHelmet(ArgOrNull(cmd, TestCommandEvaMove.HelmetKey), out args.Helmet);
            if (argReason != null)
            {
                RejectEvaMove(argReason, $"mode={ArgOrNull(cmd, TestCommandEvaMove.ModeKey) ?? string.Empty} "
                    + $"dir={ArgOrNull(cmd, TestCommandEvaMove.DirKey) ?? string.Empty} "
                    + $"seconds={ArgOrNull(cmd, TestCommandEvaMove.SecondsKey) ?? string.Empty} "
                    + $"stow={ArgOrNull(cmd, TestCommandEvaMove.StowKey) ?? string.Empty} "
                    + $"lamp={ArgOrNull(cmd, TestCommandEvaMove.LampKey) ?? string.Empty} "
                    + $"helmet={ArgOrNull(cmd, TestCommandEvaMove.HelmetKey) ?? string.Empty}");
                return;
            }

            Vessel active = FlightGlobals.ActiveVessel;
            KerbalEVA evaCtl = active != null && active.isEVA
                ? active.FindPartModuleImplementing<KerbalEVA>() : null;
            bool isEva = evaCtl != null && evaCtl.part != null;
            bool ragdoll = isEva && evaCtl.isRagdoll;
            bool hasJetpack = isEva && evaCtl.HasJetpack;
            double fuel = isEva ? ReadEvaFuel(evaCtl) : 0.0;
            bool onGround = active != null && active.LandedOrSplashed;
            bool onHull = isEva && IsOnHullNow(evaCtl);
            string refusal = TestCommandEvaMove.DecideArmRefusal(args.Mode, isEva, ragdoll, hasJetpack, fuel, onGround, onHull);
            if (refusal != null)
            {
                RejectEvaMove(refusal, $"active={(active != null ? active.vesselName : "none")} "
                    + $"isEva={Bool(isEva)} ragdoll={Bool(ragdoll)} hasJetpack={Bool(hasJetpack)} "
                    + $"fuel={fuel.ToString("F3", CultureInfo.InvariantCulture)} onGround={Bool(onGround)} onHull={Bool(onHull)}");
                return;
            }

            // Before the pack: stock may refuse it, and a refused step leaves the kerbal as he was.
            EvaMotionPoll.ReadHelmet(evaCtl, out bool helmetOn, out _);
            if (args.Helmet.HasValue && helmetOn != args.Helmet.Value)
            {
                evaCtl.ToggleHelmet(args.Helmet.Value);
                EvaMotionPoll.ReadHelmet(evaCtl, out helmetOn, out _);
                ParsekLog.Info(Tag, $"evamove helmet on={Bool(helmetOn)}");
                if (helmetOn != args.Helmet.Value)
                {
                    RejectEvaMove(TestCommandEvaMove.HelmetRefusedReason,
                        $"kerbal={active.vesselName} why={evaCtl.HelmetUnsafeReason ?? string.Empty}");
                    return;
                }
            }

            bool packBefore = evaCtl.JetpackDeployed;
            if (args.Mode == EvaMoveMode.Jetpack && !packBefore)
            {
                // Stock's own toggle: a silent no-op outside the four idle FSM states, so the
                // press is verified by re-reading the flag it flips in the same call.
                try
                {
                    evaCtl.ToggleJetpack();
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(Tag, $"evamove ToggleJetpack threw: {ex.GetType().Name}: {ex.Message}");
                    SetExecResult("ERROR", null, TestCommandEvaMove.ThrewReason);
                    return;
                }
                if (!evaCtl.JetpackDeployed)
                {
                    RejectEvaMove(TestCommandEvaMove.PackRefusedReason,
                        $"kerbal={active.vesselName} state={(evaCtl.fsm != null && evaCtl.fsm.CurrentState != null ? evaCtl.fsm.CurrentState.name : "?")}");
                    return;
                }
            }

            if (args.Lamp.HasValue && evaCtl.lampOn != args.Lamp.Value)
            {
                evaCtl.ToggleLamp();
                ParsekLog.Info(Tag, $"evamove lamp on={Bool(evaCtl.lampOn)}");
            }

            TestCommandEvaMove.AxisSigns(args.Dir, out int f, out int r, out int u);
            Transform t = evaCtl.transform;
            Vector3 worldDir = (t.forward * f + t.right * r + t.up * u).normalized;

            evaMoveVessel = active;
            evaMoveKerbal = evaCtl;
            evaMoveKerbalName = ResolveEvaKerbalName(active);
            evaMovePid = active.persistentId;
            evaMoveArgs = args;
            evaMovePhase = EvaMovePhase.Driving;
            evaMoveStartUT = Planetarium.GetUniversalTime();
            evaMoveEndUT = evaMoveStartUT + args.Seconds;
            evaMoveReleasedUT = evaMoveEndUT;
            evaMoveRef = FindEvaMoveReference(active, out evaMoveRefDistStart);
            evaMoveRefPid = evaMoveRef != null ? evaMoveRef.persistentId : 0u;
            bool boots = args.Mode == EvaMoveMode.Hull || args.Mode == EvaMoveMode.Hold;
            if (boots && evaMoveRef == null)
            {
                RejectEvaMove(TestCommandEvaMove.NoHullReason,
                    $"kerbal={active.vesselName} ship={(evaMoveRef != null ? evaMoveRef.vesselName : "none")}");
                return;
            }
            evaMoveHull = onHull || boots ? evaMoveRef : null;
            evaMoveStartBodyRel = EvaMovePosition(active);

            switch (args.Mode)
            {
                case EvaMoveMode.Hull:
                    LetGoOfHull(active);
                    break;
                case EvaMoveMode.Hold:
                    if (!onHull) LetGoOfHull(active);
                    break;
                case EvaMoveMode.Flag:
                    evaCtl.flagItems--;
                    evaCtl.fsm.RunEvent(evaCtl.On_flagPlantStart);
                    break;
                case EvaMoveMode.Jump:
                    EvaMoveInputPatch.Arm(evaCtl.part.flightID, false, Vector3.zero,
                        GameSettings.EVA_Jump, GameSettings.EVA_Run);
                    break;
                case EvaMoveMode.Walk when onHull:
                    EvaMoveInputPatch.Arm(evaCtl.part.flightID, false, worldDir,
                        f > 0 ? GameSettings.EVA_forward : f < 0 ? GameSettings.EVA_back
                            : r > 0 ? GameSettings.EVA_right : GameSettings.EVA_left);
                    break;
                default:
                    EvaMoveInputPatch.Arm(evaCtl.part.flightID, args.Mode == EvaMoveMode.Jetpack, worldDir);
                    break;
            }
            ParsekLog.Info(Tag, TestCommandEvaMove.FormatStartLine(evaMoveKerbalName, evaMovePid, args,
                evaMoveStartUT, packBefore, evaMoveRefPid, evaMoveRefDistStart));
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteEvaMove(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandEvaMove.Verb);
            Vessel v = evaMoveVessel;
            KerbalEVA k = evaMoveKerbal;
            bool alive = v != null && k != null && v.state != Vessel.State.DEAD
                && v.parts != null && v.parts.Count > 0;
            bool ragdoll = alive && k.isRagdoll;
            bool packDeployed = alive && k.JetpackDeployed;
            double ut = Planetarium.GetUniversalTime();
            double moved = alive ? (EvaMovePosition(v) - evaMoveStartBodyRel).magnitude : double.NaN;
            if (alive && (evaMoveArgs.Mode == EvaMoveMode.Hull || evaMoveArgs.Mode == EvaMoveMode.Hold))
                evaMoveEffectSeen = PollHeldOnHull(k, v, ut);
            else if (alive && !evaMoveEffectSeen)
            {
                evaMoveEffectSeen = evaMoveArgs.Mode == EvaMoveMode.Jetpack ? k.JetpackIsThrusting
                    : evaMoveArgs.Mode == EvaMoveMode.Jump ? EvaStateName(k) == EvaMotionRules.HullJumpStateName
                    : evaMoveArgs.Mode == EvaMoveMode.Flag ? HullFlagOutlivesTakeDown()
                    : TestCommandEvaMove.WalkMoved(moved);
            }
            if (evaMoveStowFires > 0) evaMovePollsSinceStow++;
            bool settled = settleCounter == 0 && !sceneTransitioning;

            EvaMoveDecision decision = TestCommandEvaMove.Decide(evaMovePhase, alive, ragdoll, ut, evaMoveEndUT,
                evaMoveEffectSeen, evaMoveArgs.Stow, packDeployed, evaMoveStowFires, evaMovePollsSinceStow,
                settled, elapsed, budget);
            switch (decision)
            {
                case EvaMoveDecision.KeepWaiting:
                    ParsekLog.VerboseRateLimited(Tag, "evamove-wait",
                        $"evamove waiting phase={evaMovePhase} ut={ut.ToString("F2", CultureInfo.InvariantCulture)} "
                        + $"endUT={evaMoveEndUT.ToString("F2", CultureInfo.InvariantCulture)} "
                        + $"effect={Bool(evaMoveEffectSeen)} moved={TestCommandEvaMove.FormatMeters(moved)} "
                        + $"pack={Bool(packDeployed)} frames={Int(EvaMoveInputPatch.FramesApplied)} "
                        + $"stowFires={Int(evaMoveStowFires)} settled={Bool(settled)} "
                        + $"state='{(alive ? EvaStateName(k) : "none")}' {DescribeEvaMoveDistance(v, alive)}");
                    return;
                case EvaMoveDecision.ReleaseDrive:
                    int frames = EvaMoveInputPatch.FramesApplied;
                    EvaMoveInputPatch.Disarm();
                    evaMovePhase = EvaMovePhase.Released;
                    evaMoveReleasedUT = ut;
                    ParsekLog.Info(Tag, $"evamove released kerbal='{evaMoveKerbalName ?? string.Empty}' "
                        + $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)} frames={Int(frames)} "
                        + $"effect={Bool(evaMoveEffectSeen)} moved={TestCommandEvaMove.FormatMeters(moved)}");
                    return;
                case EvaMoveDecision.FireStow:
                    FireEvaMoveStow();
                    return;
            }

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string kerbal = evaMoveKerbalName;
            uint evaPid = evaMovePid;
            TestCommandEvaMove.Args a = evaMoveArgs;
            double startUT = evaMoveStartUT;
            double endUT = evaMoveReleasedUT;
            bool effect = evaMoveEffectSeen;
            uint refPid = evaMoveRefPid;
            double refDistStart = evaMoveRefDistStart;
            double refDistEnd = -1.0, refSpeed = -1.0;
            Vessel refVessel = evaMoveRef;
            if (alive && refVessel != null && refVessel.state != Vessel.State.DEAD)
            {
                refDistEnd = (v.GetWorldPos3D() - refVessel.GetWorldPos3D()).magnitude;
                refSpeed = (v.obt_velocity - refVessel.obt_velocity).magnitude;
            }
            int stowFires = evaMoveStowFires;
            ClearTwoPhase();

            if (decision == EvaMoveDecision.CompleteOk)
            {
                ParsekLog.Info(Tag, $"evamove complete kerbal='{kerbal ?? string.Empty}' "
                    + $"evaPid={evaPid.ToString(CultureInfo.InvariantCulture)} mode={TestCommandEvaMove.ModeToken(a.Mode)} "
                    + $"dir={TestCommandEvaMove.DirToken(a.Dir)} effect={Bool(effect)} deployed={Bool(packDeployed)} "
                    + $"moved={TestCommandEvaMove.FormatMeters(moved)} refPid={refPid.ToString(CultureInfo.InvariantCulture)} "
                    + $"refDistEnd={TestCommandEvaMove.FormatMeters(refDistEnd)} "
                    + $"refSpeed={TestCommandEvaMove.FormatMeters(refSpeed)} stowFires={Int(stowFires)}");
                EmitExecutedTerminal(id, seq, verb, "OK",
                    TestCommandEvaMove.BuildOkPayload(kerbal, evaPid, a, startUT, endUT, effect, packDeployed,
                        refPid, refDistStart, refDistEnd, refSpeed),
                    null, dequeueHead: true);
                return;
            }

            string reason = TestCommandEvaMove.ErrorTokenFor(decision) ?? TestCommandEvaMove.TimeoutReason;
            if (decision == EvaMoveDecision.Timeout)
                TestCommandDiagnostics.Timeout(id, verb, elapsed, reason);
            ParsekLog.Error(Tag, "evamove error reason=" + reason
                + $" kerbal='{kerbal ?? string.Empty}' alive={Bool(alive)} ragdoll={Bool(ragdoll)} "
                + $"effect={Bool(effect)} pack={Bool(packDeployed)} stowFires={Int(stowFires)} "
                + $"moved={TestCommandEvaMove.FormatMeters(moved)} "
                + $"elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
        }

        private string DescribeEvaMoveDistance(Vessel v, bool alive)
        {
            Vessel near = evaMoveRef;
            if (!alive || near == null || near.state == Vessel.State.DEAD) return "refDist=none";
            return $"refDist={TestCommandEvaMove.FormatMeters((v.GetWorldPos3D() - near.GetWorldPos3D()).magnitude)} "
                + $"refSpeed={TestCommandEvaMove.FormatMeters((v.obt_velocity - near.obt_velocity).magnitude)}";
        }

        // One press of stock's own jetpack toggle to stow the pack after the input is released.
        private void FireEvaMoveStow()
        {
            evaMoveStowFires++;
            evaMovePollsSinceStow = 0;
            ParsekLog.Info(Tag, $"evamove stow press kerbal='{evaMoveKerbalName ?? string.Empty}' "
                + $"fire={Int(evaMoveStowFires)}");
            try
            {
                evaMoveKerbal.ToggleJetpack();
            }
            catch (Exception ex)
            {
                string id = completionId; long seq = completionSeq; string verb = completionVerb;
                string kerbal = evaMoveKerbalName;
                ClearTwoPhase();
                ParsekLog.Error(Tag, "evamove error reason=" + TestCommandEvaMove.ThrewReason
                    + $" kerbal='{kerbal ?? string.Empty}' {ex.GetType().Name}: {ex.Message}");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandEvaMove.ThrewReason, dequeueHead: true);
            }
        }

        // The nearest loaded, non-EVA, non-ghost vessel: what a later EvaBoard needs to reach.
        private static Vessel FindEvaMoveReference(Vessel kerbal, out double distance)
        {
            distance = -1.0;
            Vessel best = null;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (kerbal == null || loaded == null) return null;
            Vector3d pos = kerbal.GetWorldPos3D();
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (v == null || v == kerbal || v.isEVA || v.state == Vessel.State.DEAD) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                double d = (v.GetWorldPos3D() - pos).magnitude;
                if (best == null || d < distance)
                {
                    best = v;
                    distance = d;
                }
            }
            return best;
        }

        private static string EvaStateName(KerbalEVA k)
            => k.fsm != null && k.fsm.CurrentState != null ? k.fsm.CurrentState.name : string.Empty;

        private static bool IsOnHullNow(KerbalEVA k) => EvaMotionRules.IsOnHull(EvaStateName(k), false);

        /// <summary>
        /// One step a poll: answers the site name dialog, couples the flag to the part it stands on, presses its
        /// Take Down. The coupling is ours: the mod's own stands behind a mark that its 0.8.2 clears just before. True
        /// when the ship and the flag are still there after the press; stock's own code would have deleted both.
        /// </summary>
        private bool HullFlagOutlivesTakeDown()
        {
            PopupDialog popup = FindSiteRenamePopup();
            if (popup != null)
            {
                evaMoveFlagNamed |= TryInvokeSiteRenameDismiss(popup);
                return false;
            }
            Vessel ship = evaMoveHull;
            if (ship == null || ship.state == Vessel.State.DEAD) return false;
            FlagSite flag = ship.FindPartModuleImplementing<FlagSite>();
            if (flag == null)
            {
                CoupleHullFlag(ship);
                return false;
            }
            Part flagPart = flag.part;
            int before = ship.parts.Count;
            flag.Events["TakeDown"].Invoke();
            bool kept = ship != null && ship.state != Vessel.State.DEAD && ship.parts.Contains(flagPart);
            ParsekLog.Info(Tag, $"evamove flag take down pressed ship='{ship.vesselName}' "
                + $"pid={ship.persistentId.ToString(CultureInfo.InvariantCulture)} partsBefore={Int(before)} "
                + $"parts={Int(ship.parts.Count)} kept={Bool(kept)}");
            return kept;
        }

        // Once the dialog is answered and the flag stands (stock shows Take Down only then): a flag still unfolding
        // would pin the ship to a point in space when it is done. Stock marks a standing flag as in the ground for
        // good, and Part.Couple would hand that on and land the ship in orbit, so the marks go first.
        private void CoupleHullFlag(Vessel ship)
        {
            if (!evaMoveFlagNamed) return;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                FlagSite flag = v != null && v.vesselType == VesselType.Flag && !GhostMapPresence.IsGhostMapVessel(v.persistentId)
                    ? v.FindPartModuleImplementing<FlagSite>() : null;
                if (flag == null || !flag.Events["TakeDown"].active) continue;
                ConfigurableJoint hold = flag.GetComponent<ConfigurableJoint>();
                Part at = hold != null && hold.connectedBody != null ? hold.connectedBody.GetComponent<Part>() : null;
                if (at == null || at.vessel != ship) at = ship.rootPart;
                ParsekLog.Info(Tag, $"evamove flag coupled ship='{ship.vesselName}' part={at.partInfo?.name ?? "?"} "
                    + $"flagPid={v.persistentId.ToString(CultureInfo.InvariantCulture)} held={Bool(hold != null)}");
                flag.part.PermanentGroundContact = false;
                v.permanentGroundContact = false;
                VesselType type = ship.vesselType;
                flag.part.attachMode = AttachModes.SRF_ATTACH;
                flag.part.Couple(at);
                ship.vesselType = type;
                if (hold != null) Destroy(hold);
                return;
            }
        }

        /// <summary>
        /// Puts the kerbal's feet on the side of the ship the signs name, in the ship's own frame: on the
        /// first part a ray from outside towards its centre of mass meets, upright on it, facing the nose
        /// and moving with it. The boots take hold by themselves. False with nothing touched when there is
        /// no ship or the ray meets none of it.
        /// </summary>
        private static bool TryPutOnHull(KerbalEVA eva, Vessel kerbal, Vessel ship, int f, int r, int u)
        {
            const float reach = 60f;
            const int partsLayer = 1;
            if (ship == null || ship.packed || kerbal.packed || eva.footPivot == null || eva.part.rb == null)
                return false;
            Transform s = ship.transform;
            Vector3 side = s.forward * f + s.right * r + s.up * u;
            RaycastHit[] hits = Physics.RaycastAll(ship.CoM + side * reach, -side, reach, partsLayer,
                QueryTriggerInteraction.Ignore);
            Part hull = null;
            RaycastHit at = default(RaycastHit);
            for (int i = 0; i < hits.Length; i++)
            {
                Part p = hits[i].collider.GetComponentInParent<Part>();
                if (p == null || p.vessel != ship || p.rb == null || (hull != null && hits[i].distance >= at.distance))
                    continue;
                hull = p;
                at = hits[i];
            }
            if (hull == null) return false;

            Vector3 facing = Vector3.ProjectOnPlane(u == 0 ? s.up : s.forward, at.normal);
            kerbal.SetRotation(Quaternion.LookRotation(facing, at.normal));
            kerbal.SetPosition(kerbal.transform.position + (at.point + at.normal * 0.05f - eva.footPivot.position));
            // The boots read the rigidbody, which follows its transform only at the next sync.
            Physics.SyncTransforms();
            eva.part.rb.velocity = hull.rb.GetPointVelocity(at.point);
            eva.part.rb.angularVelocity = hull.rb.angularVelocity;
            kerbal.ActionGroups.SetGroup(KSPActionGroup.Gear, true);
            ParsekLog.Info(Tag, $"evamove put on hull kerbal='{kerbal.vesselName}' ship='{ship.vesselName}' "
                + $"part={hull.partInfo?.name ?? "?"} pid={hull.persistentId.ToString(CultureInfo.InvariantCulture)}");
            return true;
        }

        /// <summary>
        /// Switches the boots off; the poll puts him on the hull once he floats. Never moved while they hold him:
        /// they lock him to the part with a joint half a second after they grip, and moved under a running grip he is
        /// locked where he lands, feet in the hull, and thrown off at 16 m/s (EVA-33, `2027-01-01_2310`).
        /// </summary>
        private void LetGoOfHull(Vessel kerbal)
        {
            kerbal.ActionGroups.SetGroup(KSPActionGroup.Gear, false);
            evaMovePutPending = true;
            evaMoveHeldSinceUT = double.NaN;
            evaMovePutUT = Planetarium.GetUniversalTime();
            evaMoveEndUT = Math.Max(evaMoveEndUT, evaMovePutUT + TestCommandEvaMove.HullGripSeconds);
        }

        private bool PollHeldOnHull(KerbalEVA k, Vessel v, double ut)
        {
            bool onHull = IsOnHullNow(k);
            if (evaMovePutPending)
            {
                // Two physics steps at least: the mod reads its switch once a frame.
                if (onHull || ut - evaMovePutUT < 0.04) return false;
                Joint[] joints = k.part.GetComponents<Joint>();
                for (int i = 0; i < joints.Length; i++)
                    if (joints[i].connectedBody != null
                        && joints[i].connectedBody.GetComponentInParent<Part>()?.vessel == evaMoveRef) return false;
                evaMovePutPending = false;
                evaMovePuts++;
                evaMovePutUT = ut;
                TestCommandEvaMove.AxisSigns(evaMoveArgs.Dir, out int f, out int r, out int u);
                if (!TryPutOnHull(k, v, evaMoveRef, f, r, u))
                {
                    evaMovePuts = TestCommandEvaMove.MaxHullPuts;
                    ParsekLog.Warn(Tag, $"evamove no hull under the spot kerbal='{evaMoveKerbalName ?? string.Empty}' "
                        + $"ship='{(evaMoveRef != null ? evaMoveRef.vesselName : "none")}'");
                    return false;
                }
                evaMoveStartBodyRel = EvaMovePosition(v);
                evaMoveEndUT = ut + Math.Max(evaMoveArgs.Seconds,
                    TestCommandEvaMove.HullGripSeconds + TestCommandEvaMove.HeldSeconds);
                return false;
            }

            double speed = evaMoveRef != null ? (v.obt_velocity - evaMoveRef.obt_velocity).magnitude : double.NaN;
            bool wasHeld = evaMoveEffectSeen;
            bool held = TestCommandEvaMove.IsHeld(onHull, speed, ut, ref evaMoveHeldSinceUT);
            if (held && !wasHeld)
                ParsekLog.Info(Tag, $"evamove held kerbal='{evaMoveKerbalName ?? string.Empty}' "
                    + $"since={evaMoveHeldSinceUT.ToString("F2", CultureInfo.InvariantCulture)} puts={Int(evaMovePuts)} "
                    + DescribeEvaMoveDistance(v, true));
            if (evaMovePhase == EvaMovePhase.Driving
                && TestCommandEvaMove.ShouldPutAgain(onHull, ut, evaMovePutUT, evaMovePuts))
            {
                ParsekLog.Info(Tag, $"evamove not held, put back kerbal='{evaMoveKerbalName ?? string.Empty}' "
                    + $"state='{EvaStateName(k)}' puts={Int(evaMovePuts)} {DescribeEvaMoveDistance(v, true)}");
                LetGoOfHull(v);
            }
            return held;
        }

        // On a hull the ship is the frame, turning or not; else the body.
        private Vector3d EvaMovePosition(Vessel v)
            => evaMoveHull != null && evaMoveHull.transform != null
                ? (Vector3d)evaMoveHull.transform.InverseTransformPoint(v.GetWorldPos3D())
                : BodyRelativePosition(v);

        // Body-relative position: immune to the floating-origin shifts a world position takes.
        private static Vector3d BodyRelativePosition(Vessel v)
            => v.mainBody != null ? v.GetWorldPos3D() - v.mainBody.position : v.GetWorldPos3D();

        // KerbalEVA.Fuel reads the jetpack's propellant resource, which is absent on a kerbal
        // with no jetpack; such a kerbal reads 0.
        private static double ReadEvaFuel(KerbalEVA evaCtl)
        {
            try
            {
                return evaCtl.Fuel;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        // A move must never leave its input drive or stale references behind.
        private void ResetEvaMoveState()
        {
            EvaMoveInputPatch.Disarm();
            evaMoveVessel = null;
            evaMoveKerbal = null;
            evaMoveKerbalName = null;
            evaMovePid = 0u;
            evaMoveArgs = default(TestCommandEvaMove.Args);
            evaMovePhase = EvaMovePhase.Driving;
            evaMoveStartUT = 0.0;
            evaMoveEndUT = 0.0;
            evaMoveReleasedUT = 0.0;
            evaMoveStartBodyRel = Vector3d.zero;
            evaMoveEffectSeen = false;
            evaMoveStowFires = 0;
            evaMovePollsSinceStow = 0;
            evaMoveRef = null;
            evaMoveRefPid = 0u;
            evaMoveRefDistStart = -1.0;
            evaMoveHull = null;
            evaMoveFlagNamed = false;
            evaMovePutPending = false;
            evaMovePuts = 0;
            evaMovePutUT = 0.0;
            evaMoveHeldSinceUT = double.NaN;
        }

        private void RejectEvaMove(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"evamove rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
