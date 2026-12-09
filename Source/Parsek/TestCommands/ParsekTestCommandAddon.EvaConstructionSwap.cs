// ParsekTestCommandAddon partial: the EvaGroundScience construction swap (lane EVA-20).
// =====================================================================================
// Thin Unity applier for `EvaGroundScience action=swap part=<inventory part> target=<part>`.
// Decisions live in the pure sibling TestCommandEvaConstructionSwap (xUnit-covered); this
// file samples live KSP state and drives stock's own EVA construction mode through the click
// a player makes while HOLDING a part over a part of a loose vessel:
//
//   open the construction panel, click the kerbal's inventory slot holding `part` (stock
//   builds and holds it), pose the held part each frame beside the kerbal (away from the
//   target's vessel) with stock's own CheckAttach finding no attachment, then press the mouse
//   once with the target as the hovered part. Stock's DropPartInput drops the held part as a
//   new DroppedPart vessel, and in the same frame PickupPartInput -> PickupPart picks the
//   target up and calls Die() on its WHOLE Debris / DroppedPart vessel (decompiled KSP
//   1.12.5; the path todo's #3082 bullet describes). The picked part is then stored in an
//   empty slot by a slot click, and the panel is closed with nothing held.
//
// THE INJECTION (runtime-only, removed as soon as stock acted and by ClearTwoPhase): two
// transpilers swap the key / pointer / pane / panel-hover reads of DropPartInput and
// PickupPartInput for the shared shims; a prefix on PickupPartInput writes Mouse.HoveredPart
// with the target on the armed frame, so stock's own reads there and in PickupPart, and
// Parsek's EvaConstructionPickupScopePatch prefix, all name the part a cursor over it would;
// a postfix on UpdatePartPlacementPosition poses the held part and writes stock's own
// attachment, placement rule and collider veto for that pose. AttachInput and DetachInput
// are not touched: with no attachment AttachInput does nothing on a real click either, and
// DetachInput returns at its first line while a part is held.
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>The swap pose the placement postfix holds, and what it saw.</summary>
    internal sealed class EvaConstructionSwapPose
    {
        internal Part Target;
        internal Vessel AwayFrom;
        internal Vessel Kerbal;
        internal int Checks;
        internal int ConsecutiveReady;
        internal int NonReadyChecks;
        internal SwapPoseVerdict LastVerdict = SwapPoseVerdict.NoHeldPart;
        internal bool HaveVerdict;
        internal string LastLine;
        internal string LastError;
    }

    internal static partial class EvaConstructionInputInjection
    {
        internal const string DropPartInputName = "DropPartInput";
        internal const string PickupPartInputName = "PickupPartInput";

        /// <summary>Swap only: the pose the placement postfix holds.</summary>
        internal static EvaConstructionSwapPose SwapPose;

        private static readonly FieldInfo IsPlacementValidField =
            AccessTools.Field(typeof(EVAConstructionModeEditor), "isPlacementValid");
        private static readonly FieldInfo MouseHoveredPartField =
            typeof(Mouse).GetField("HoveredPart", BindingFlags.Static | BindingFlags.Public);

        /// <summary>The members the swap reads or writes that did not resolve, comma
        /// separated; null when all did.</summary>
        internal static string MissingSwapMembers()
        {
            var missing = new List<string>();
            if (AttachmentField == null) missing.Add("attachment");
            if (AttachmentPossibleField == null) missing.Add("attachmentPossible");
            if (AllowSrfAttachmentField == null) missing.Add("allowSrfAttachment");
            if (IsPlacementValidField == null) missing.Add("isPlacementValid");
            if (CheckAttachMethod == null) missing.Add(CheckAttachName);
            if (CargoCollidersField == null) missing.Add("Part.cargoColliders");
            if (AttPossible == null || AttPotentialParent == null || AttPosition == null)
                missing.Add("Attachment.fields");
            if (MouseHoveredPartField == null) missing.Add("Mouse.HoveredPart");
            if (Method(PlacementName) == null) missing.Add(PlacementName);
            if (Method(DropPartInputName) == null) missing.Add(DropPartInputName);
            if (Method(PickupPartInputName) == null) missing.Add(PickupPartInputName);
            return missing.Count == 0 ? null : string.Join(",", missing.ToArray());
        }

        internal static bool InstallSwap(out string reason)
        {
            reason = null;
            if (Installed) Remove();
            MethodInfo drop = Method(DropPartInputName);
            MethodInfo pick = Method(PickupPartInputName);
            MethodInfo placement = Method(PlacementName);
            if (!PreScan(drop, TestCommandEvaConstructionSwap.DropPartInputSites, out string badSite, out string dropCounts))
            {
                reason = "injection-site-count";
                ParsekLog.Warn("TestCommands", "evagroundscience construction injection refused reason=" + reason
                    + " method=" + DropPartInputName + " site=" + badSite + " counts=" + dropCounts);
                return false;
            }
            if (!PreScan(pick, TestCommandEvaConstructionSwap.PickupPartInputSites, out badSite, out string pickCounts))
            {
                reason = "injection-site-count";
                ParsekLog.Warn("TestCommands", "evagroundscience construction injection refused reason=" + reason
                    + " method=" + PickupPartInputName + " site=" + badSite + " counts=" + pickCounts);
                return false;
            }
            const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo dropTranspiler = typeof(EvaConstructionInputInjection).GetMethod(nameof(DropTranspiler), F);
            MethodInfo pickTranspiler = typeof(EvaConstructionInputInjection).GetMethod(nameof(PickupTranspiler), F);
            MethodInfo hoverPrefix = typeof(EvaConstructionInputInjection).GetMethod(nameof(SwapHoverPrefix), F);
            MethodInfo postfix = typeof(EvaConstructionInputInjection).GetMethod(nameof(SwapPlacementPostfix), F);
            if (dropTranspiler == null || pickTranspiler == null || hoverPrefix == null || postfix == null
                || placement == null)
            {
                reason = "injection-target-missing";
                ParsekLog.Warn("TestCommands", "evagroundscience construction injection refused reason=" + reason
                    + " method=swap placement=" + (placement != null));
                return false;
            }
            try
            {
                if (harmony == null) harmony = new Harmony(HarmonyId);
                harmony.Patch(drop, transpiler: new HarmonyMethod(dropTranspiler));
                harmony.Patch(pick, prefix: new HarmonyMethod(hoverPrefix), transpiler: new HarmonyMethod(pickTranspiler));
                harmony.Patch(placement, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception ex)
            {
                reason = "injection-patch-threw";
                ParsekLog.Warn("TestCommands", "evagroundscience construction injection patch threw: "
                    + ex.GetType().Name + ": " + ex.Message);
                try { harmony.UnpatchAll(HarmonyId); } catch (Exception) { }
                return false;
            }
            Installed = true;
            ArmedFrame = -1;
            MouseUpAnswered = 0;
            PointerAnswered = 0;
            PaneAnswered = 0;
            HoverAnswered = 0;
            HoveredPartAnswered = 0;
            KeyUpAnswered = 0;
            ParsekLog.Info("TestCommands", "evagroundscience construction injection installed id=" + HarmonyId
                + " method=" + DropPartInputName + "+" + PickupPartInputName
                + " sites=" + dropCounts + ";" + pickCounts + " prefix=hoveredPart postfix=true");
            return true;
        }

        private static IEnumerable<CodeInstruction> DropTranspiler(IEnumerable<CodeInstruction> instructions)
            => Swap(instructions, TestCommandEvaConstructionSwap.DropPartInputSites);

        private static IEnumerable<CodeInstruction> PickupTranspiler(IEnumerable<CodeInstruction> instructions)
            => Swap(instructions, TestCommandEvaConstructionSwap.PickupPartInputSites);

        public static bool KeyUpShim(KeyCode key)
        {
            if (key == KeyCode.Mouse0 && Armed())
            {
                KeyUpAnswered++;
                return true;
            }
            return Input.GetKeyUp(key);
        }

        // Writes the real field, not a per-read swap: PickupPartInput reads it twice, and
        // PickupPart and Parsek's own pick-up scope patch read it again inside the call.
        private static void SwapHoverPrefix()
        {
            if (!Armed() || HoverTarget == null) return;
            Mouse.HoveredPart = HoverTarget;
            HoveredPartAnswered++;
        }

        private static void SwapPlacementPostfix(EVAConstructionModeEditor __instance)
        {
            EvaConstructionSwapPose pose = SwapPose;
            if (pose == null || __instance == null) return;
            try
            {
                PoseAway(__instance, pose);
            }
            catch (Exception ex)
            {
                pose.ConsecutiveReady = 0;
                pose.LastError = ex.GetType().Name + ": " + ex.Message;
                try { IsPlacementValidField.SetValue(__instance, false); } catch (Exception) { }
                ParsekLog.WarnRateLimited("TestCommands", "evaconstruction-swap-pose-threw",
                    "evagroundscience swap pose threw: " + pose.LastError);
            }
        }

        private static void PoseAway(EVAConstructionModeEditor editor, EvaConstructionSwapPose pose)
        {
            pose.Checks++;
            Part held = editor.SelectedPart;
            Vessel active = pose.Kerbal;
            if (held == null || active == null)
            {
                IsPlacementValidField.SetValue(editor, false);
                RecordSwap(pose, SwapPoseVerdict.NoHeldPart, false, null, false, 0, null, double.NaN, double.NaN);
                return;
            }

            Vector3 from = active.GetWorldPos3D();
            Vector3 up = active.mainBody != null
                ? (Vector3)(active.GetWorldPos3D() - active.mainBody.position).normalized
                : active.transform.up;
            Vector3 away = pose.AwayFrom != null
                ? Vector3.ProjectOnPlane(from - (Vector3)pose.AwayFrom.GetWorldPos3D(), up)
                : Vector3.zero;
            if (away.sqrMagnitude < 1e-6f) away = Vector3.ProjectOnPlane(active.transform.forward, up);
            if (away.sqrMagnitude < 1e-6f) away = Vector3.ProjectOnPlane(active.transform.right, up);
            double bearing = TestCommandEvaConstructionSwap.PoseBearingDegrees(pose.NonReadyChecks);
            Vector3 side = Quaternion.AngleAxis((float)bearing, up) * away.normalized;
            held.transform.position = from + side * (float)TestCommandEvaConstructionSwap.PoseOffsetMeters
                + up * (float)TestCommandEvaConstructionSwap.PoseLiftMeters;
            double offset = Vector3.Distance(held.transform.position, from);

            // Stock's own CheckAttach at the pose, surface attach off (the target takes none,
            // checked before the press; a mouse-ray surface hit would read the real cursor).
            object attachment;
            bool allowSrf = (bool)AllowSrfAttachmentField.GetValue(editor);
            AllowSrfAttachmentField.SetValue(editor, false);
            try
            {
                attachment = CheckAttachMethod.Invoke(editor, new object[] { held });
            }
            finally
            {
                AllowSrfAttachmentField.SetValue(editor, allowSrf);
            }
            bool possible = attachment != null && (bool)AttPossible.GetValue(attachment);
            Part parent = attachment != null ? AttPotentialParent.GetValue(attachment) as Part : null;
            Vector3 position = attachment != null ? (Vector3)AttPosition.GetValue(attachment) : Vector3.zero;
            bool attachPossible = possible
                && Vector3.Distance(position, active.ReferenceTransform.position) < GameSettings.EVA_CONSTRUCTION_RANGE;

            bool placementValid = TestCommandEvaConstructionSwap.IsPlacementValidForHover(
                pose.Target != null, held.attachRules.allowSrfAttach, held.attachRules.allowStack);

            // Stock's collider veto with no attachment: any trigger contact that is not the
            // held part itself (a contact with no part - terrain, a building - counts too).
            int blockers = 0;
            var blockerNames = new List<string>();
            var colliders = CargoCollidersField.GetValue(held) as List<Collider>;
            if (colliders != null)
            {
                for (int i = 0; i < colliders.Count; i++)
                {
                    Collider c = colliders[i];
                    if (c == null) continue;
                    Part owner = FlightGlobals.GetPartUpwardsCached(c.gameObject);
                    if (owner != null && owner.persistentId == held.persistentId) continue;
                    blockers++;
                    if (blockerNames.Count < 4)
                        blockerNames.Add(owner != null ? owner.partInfo != null ? owner.partInfo.name : owner.name
                            : c.gameObject.name);
                }
            }

            SwapPoseVerdict verdict = TestCommandEvaConstructionSwap.DecideSwapPose(
                true, attachPossible, placementValid, blockers);
            AttachmentField.SetValue(editor, attachment);
            AttachmentPossibleField.SetValue(editor, attachPossible);
            IsPlacementValidField.SetValue(editor, placementValid && blockers == 0 && !attachPossible);
            held.potentialParent = attachPossible ? parent : null;
            if (verdict != SwapPoseVerdict.Ready) pose.NonReadyChecks++;
            RecordSwap(pose, verdict, attachPossible,
                parent != null && parent.partInfo != null ? parent.partInfo.name : null, placementValid,
                blockers, blockerNames.Count == 0 ? null : string.Join("+", blockerNames.ToArray()),
                bearing, offset);
        }

        private static void RecordSwap(EvaConstructionSwapPose pose, SwapPoseVerdict verdict, bool attachPossible,
            string parent, bool placementValid, int blockers, string blockerNames, double bearing, double offset)
        {
            pose.ConsecutiveReady = verdict == SwapPoseVerdict.Ready ? pose.ConsecutiveReady + 1 : 0;
            Part target = pose.Target;
            string line = TestCommandEvaConstructionSwap.FormatSwapCheckLine(pose.Checks, verdict, attachPossible,
                parent, placementValid, blockers, blockerNames, bearing, offset,
                target != null && target.partInfo != null ? target.partInfo.name : null,
                target != null ? target.persistentId : 0u);
            pose.LastLine = line;
            if (!pose.HaveVerdict || pose.LastVerdict != verdict)
                ParsekLog.Info("TestCommands", line);
            else
                ParsekLog.VerboseRateLimited("TestCommands", "evaconstruction-swap-check", line, 1.0);
            pose.HaveVerdict = true;
            pose.LastVerdict = verdict;
        }
    }

    public partial class ParsekTestCommandAddon
    {
        // ----- swap state (re-armed in ResetSwapState, from ResetConstructionState) -----
        private int swapVesselPartsBefore;
        private uint swapPickedHeldPid;
        private string swapTargetVesselName;

        private void ResetSwapState()
        {
            swapVesselPartsBefore = 0;
            swapPickedHeldPid = 0u;
            swapTargetVesselName = null;
        }

        /// <summary>The swap's own stock-member and IL checks (the shared ones ran first).</summary>
        private bool SwapPreconditions()
        {
            string missing = EvaConstructionInputInjection.MissingSwapMembers();
            if (missing != null)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=stock-member-missing members={missing}");
                SetExecResult("REJECTED", null, "stock-member-missing");
                return false;
            }
            if (!EvaConstructionInputInjection.PreScan(
                    EvaConstructionInputInjection.Method(EvaConstructionInputInjection.DropPartInputName),
                    TestCommandEvaConstructionSwap.DropPartInputSites, out string badSite, out string counts)
                || !EvaConstructionInputInjection.PreScan(
                    EvaConstructionInputInjection.Method(EvaConstructionInputInjection.PickupPartInputName),
                    TestCommandEvaConstructionSwap.PickupPartInputSites, out badSite, out counts))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=injection-site-count method=swap "
                    + $"site={badSite} counts={counts}");
                SetExecResult("REJECTED", null, "injection-site-count");
                return false;
            }
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                ParsekLog.Warn(Tag, "evagroundscience refused reason=no-event-system");
                SetExecResult("REJECTED", null, "no-event-system");
                return false;
            }
            return true;
        }

        private void StartConstructionSwap(ParsedCommand cmd, Vessel kerbal, ModuleInventoryPart inv, string part)
        {
            string target = TestCommandEvaGroundScience.NormalizePartName(ArgOrNull(cmd, TestCommandEvaConstruction.TargetArg));
            if (!TestCommandEvaConstructionSwap.TryValidateSwapArgs(part, target, out string argError))
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason={argError}");
                SetExecResult("REJECTED", null, argError);
                return;
            }
            if (!ConstructionPreconditions(kerbal, false, true)) return;
            int slot = TestCommandEvaGroundScience.FindSlotHolding(InventorySlotNames(inv), part);
            if (slot < 0)
            {
                ParsekLog.Warn(Tag, $"evagroundscience refused reason=part-not-in-inventory part={part} "
                    + $"inventory={DescribeInventory(inv)}");
                SetExecResult("REJECTED", null, "part-not-in-inventory");
                return;
            }

            // Stock measures the hovered part's transform from the kerbal (PickupPartInput).
            Vector3 from = kerbal.GetWorldPos3D();
            var parts = new List<Part>();
            var candidates = new List<SwapCandidate>();
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v == kerbal || v.isEVA || v.parts == null) continue;
                bool loose = v.vesselType == VesselType.Debris || v.vesselType == VesselType.DroppedPart;
                foreach (Part p in v.parts)
                {
                    if (p == null) continue;
                    candidates.Add(new SwapCandidate
                    {
                        Index = parts.Count,
                        PartName = PartName(p),
                        DistanceMeters = Vector3.Distance(p.transform.position, from),
                        IsLooseVessel = loose,
                        ChildCount = p.children != null ? p.children.Count : 0,
                        HasCargoModule = p.FindModuleImplementing<ModuleCargoPart>() != null,
                        HasCrew = p.protoModuleCrew != null && p.protoModuleCrew.Count > 0,
                        VesselPartCount = v.parts.Count,
                    });
                    parts.Add(p);
                }
            }
            SwapTargetChoice choice = TestCommandEvaConstructionSwap.ChooseSwapTarget(
                candidates, target, GameSettings.EVA_CONSTRUCTION_RANGE);
            if (choice.Decision != SwapTargetDecision.Found)
            {
                string reason = TestCommandEvaConstructionSwap.SwapRefusalReason(choice.Decision);
                ParsekLog.Warn(Tag, $"evagroundscience refused reason={reason} target={target} "
                    + $"nearest={(choice.NearestDistanceMeters == double.MaxValue ? "none" : Fmt2(choice.NearestDistanceMeters))} "
                    + $"range={Fmt2(GameSettings.EVA_CONSTRUCTION_RANGE)}");
                SetExecResult("REJECTED", null, reason);
                return;
            }
            Part chosen = parts[choice.Candidate.Index];
            groundSciSlot = slot;
            constructionTargetName = target;
            constructionTargetPart = chosen;
            constructionTargetVessel = chosen.vessel;
            constructionTargetVesselPid = chosen.vessel != null ? chosen.vessel.persistentId : 0u;
            swapVesselPartsBefore = choice.Candidate.VesselPartCount;
            swapTargetVesselName = chosen.vessel != null ? chosen.vessel.vesselName : null;
            groundSciTargetPartPid = chosen.persistentId;
            groundSciDistance = choice.Candidate.DistanceMeters;
            ParsekLog.Info(Tag, $"evagroundscience swap start kerbal={kerbal.vesselName} part={part} "
                + $"slot={slot.ToString(CultureInfo.InvariantCulture)} inventory={DescribeInventory(inv)} "
                + $"target={target} partPid={chosen.persistentId} vessel='{swapTargetVesselName ?? "?"}' "
                + $"vesselPid={constructionTargetVesselPid} "
                + $"vesselType={(chosen.vessel != null ? chosen.vessel.vesselType.ToString() : "?")} "
                + $"vesselParts={swapVesselPartsBefore.ToString(CultureInfo.InvariantCulture)} "
                + $"distance={Fmt2(choice.Candidate.DistanceMeters)} range={Fmt2(GameSettings.EVA_CONSTRUCTION_RANGE)}");
            OpenConstructionPanelOrFail(kerbal);
        }

        private void StepSwap(EVAConstructionModeController controller, EVAConstructionModeEditor editor,
            Vessel kerbal, ModuleInventoryPart inv, double elapsed, double budget)
        {
            switch (constructionPhase)
            {
                case ConstructionPhase.OpenPanel:
                {
                    if (!controller.IsOpen)
                    {
                        FinishConstruction("ERROR", null, "panel-closed", elapsed, SwapDiag());
                        return;
                    }
                    if (editor.SelectedPart != null)
                    {
                        FinishConstruction("ERROR", null, "already-holding", elapsed, SwapDiag());
                        return;
                    }
                    if (ClickConstructionSlot(inv, groundSciSlot, "swap", out string diag))
                    {
                        EnterConstructionPhase(ConstructionPhase.WaitHeld);
                        return;
                    }
                    if (FramesInConstructionPhase() >= TestCommandEvaConstruction.UiWaitFrames)
                        FinishConstruction("ERROR", null, "construction-slot-missing", elapsed, diag + " " + SwapDiag());
                    return;
                }
                case ConstructionPhase.WaitHeld:
                {
                    Part held = editor.SelectedPart;
                    if (held == null || PartName(held) != groundSciPart)
                    {
                        if (FramesInConstructionPhase() >= TestCommandEvaConstruction.UiWaitFrames)
                            FinishConstruction("ERROR", null, "construction-pick-failed", elapsed, SwapDiag());
                        return;
                    }
                    Part target = constructionTargetPart;
                    if (target == null || FlightRecorder.FindVesselByPid(constructionTargetVesselPid) == null)
                    {
                        FinishConstruction("ERROR", null, "swap-target-lost", elapsed, SwapDiag());
                        return;
                    }
                    bool heldSrf = held.attachRules.srfAttach;
                    bool targetSrf = target.attachRules.allowSrfAttach;
                    ParsekLog.Info(Tag, $"evagroundscience swap held part={groundSciPart} heldPid={held.persistentId} "
                        + $"srfAttach={Bool(heldSrf)} allowSrfAttach={Bool(held.attachRules.allowSrfAttach)} "
                        + $"allowStack={Bool(held.attachRules.allowStack)} target={constructionTargetName} "
                        + $"targetAllowsSrfAttach={Bool(targetSrf)}");
                    if (TestCommandEvaConstructionSwap.IsSurfaceAttachTarget(heldSrf, targetSrf))
                    {
                        // A real click there surface-attaches the held part instead; leave it
                        // held (closing the panel would drop it) and fail loudly.
                        FinishConstruction("ERROR", null, "swap-target-takes-surface-attach", elapsed, SwapDiag());
                        return;
                    }
                    if (!EvaConstructionInputInjection.InstallSwap(out string reason))
                    {
                        FinishConstruction("ERROR", null, reason, elapsed, SwapDiag());
                        return;
                    }
                    EvaConstructionInputInjection.HoverTarget = target;
                    EvaConstructionInputInjection.SwapPose = new EvaConstructionSwapPose
                    {
                        Target = target,
                        AwayFrom = constructionTargetVessel,
                        Kerbal = kerbal,
                    };
                    constructionVesselsBeforeDrop = new HashSet<uint>();
                    foreach (Vessel v in FlightGlobals.Vessels)
                        if (v != null) constructionVesselsBeforeDrop.Add(v.persistentId);
                    EnterConstructionPhase(ConstructionPhase.Pressing);
                    return;
                }
                case ConstructionPhase.Pressing:
                {
                    bool alive = FlightRecorder.FindVesselByPid(constructionTargetVesselPid) != null;
                    Part held = editor.SelectedPart;
                    string heldName = held != null ? PartName(held) : null;
                    int sinceLast = constructionLastPressFrame < 0 ? int.MaxValue : Time.frameCount - constructionLastPressFrame;
                    SwapProgress progress = TestCommandEvaConstructionSwap.DecideSwapProgress(alive, heldName,
                        groundSciPart, constructionTargetName, constructionPresses, sinceLast);
                    switch (progress)
                    {
                        case SwapProgress.Taken:
                        {
                            swapPickedHeldPid = held != null ? held.persistentId : 0u;
                            EvaConstructionSwapPose pose = EvaConstructionInputInjection.SwapPose;
                            string lastCheck = pose != null ? pose.LastLine : null;
                            EvaConstructionInputInjection.Remove();
                            PollSwapDropped(kerbal);
                            ParsekLog.Info(Tag, $"evagroundscience swap swapped part={constructionTargetName} "
                                + $"partPid={groundSciTargetPartPid} heldPid={swapPickedHeldPid} "
                                + $"vessel='{swapTargetVesselName ?? "?"}' vesselPid={constructionTargetVesselPid} "
                                + $"vesselAlive=false vesselPartsBefore={swapVesselPartsBefore.ToString(CultureInfo.InvariantCulture)} "
                                + $"dropped={groundSciPart} droppedVesselPid={constructionDroppedVesselPid} "
                                + $"presses={constructionPresses.ToString(CultureInfo.InvariantCulture)} lastCheck='{lastCheck ?? "<none>"}'");
                            EnterConstructionPhase(ConstructionPhase.Stow);
                            return;
                        }
                        case SwapProgress.Wait:
                            return;
                        case SwapProgress.PickupNotTaken:
                            PollSwapDropped(kerbal);
                            FinishConstruction("ERROR", null, "swap-pickup-not-taken", elapsed,
                                $"vesselAlive={Bool(alive)} droppedVesselPid={constructionDroppedVesselPid} " + SwapDiag());
                            return;
                        case SwapProgress.HeldOther:
                            FinishConstruction("ERROR", null, "swap-held-other", elapsed,
                                $"held={heldName} vesselAlive={Bool(alive)} " + SwapDiag());
                            return;
                        case SwapProgress.HeldLost:
                            FinishConstruction("ERROR", null, "held-part-lost", elapsed, SwapDiag());
                            return;
                    }
                    if (!alive)
                    {
                        FinishConstruction("ERROR", null, "swap-target-lost", elapsed, SwapDiag());
                        return;
                    }
                    EvaConstructionSwapPose current = EvaConstructionInputInjection.SwapPose;
                    int ready = current != null ? current.ConsecutiveReady : 0;
                    ConstructionPressDecision d = TestCommandEvaConstruction.DecidePress(ready, constructionPresses, sinceLast);
                    if (d == ConstructionPressDecision.Press)
                    {
                        constructionPresses++;
                        constructionLastPressFrame = Time.frameCount;
                        EvaConstructionInputInjection.ArmedFrame = Time.frameCount + 1;
                        ParsekLog.Info(Tag, $"evagroundscience swap press armed n={constructionPresses.ToString(CultureInfo.InvariantCulture)} "
                            + $"frame={EvaConstructionInputInjection.ArmedFrame.ToString(CultureInfo.InvariantCulture)} "
                            + $"target={constructionTargetName} partPid={groundSciTargetPartPid} "
                            + $"consecutiveReady={ready.ToString(CultureInfo.InvariantCulture)} "
                            + $"lastCheck='{(current != null ? current.LastLine : "<none>")}'");
                    }
                    else if (d == ConstructionPressDecision.GiveUp)
                    {
                        FinishConstruction("ERROR", null, "swap-not-taken", elapsed, SwapDiag());
                    }
                    return;
                }
                case ConstructionPhase.Stow:
                {
                    PollSwapDropped(kerbal);
                    int slot = inv.FirstEmptySlot();
                    if (slot >= 0 && ClickConstructionSlot(inv, slot, "swap", out string diag))
                    {
                        constructionKerbalSlot = slot;
                        EnterConstructionPhase(ConstructionPhase.WaitStored);
                        return;
                    }
                    if (FramesInConstructionPhase() >= TestCommandEvaConstruction.UiWaitFrames)
                        FinishConstruction("ERROR", null, "stow-slot-missing", elapsed,
                            $"inventory={DescribeInventory(inv)} " + SwapDiag());
                    return;
                }
                case ConstructionPhase.WaitStored:
                {
                    PollSwapDropped(kerbal);
                    int slot = TestCommandEvaGroundScience.FindSlotHolding(InventorySlotNames(inv), constructionTargetName);
                    if (editor.SelectedPart == null && slot >= 0)
                    {
                        constructionKerbalSlot = slot;
                        ParsekLog.Info(Tag, $"evagroundscience swap stowed part={constructionTargetName} "
                            + $"slot={slot.ToString(CultureInfo.InvariantCulture)} inventory={DescribeInventory(inv)}");
                        CloseConstructionPanel(controller, editor, "swap");
                        EnterConstructionPhase(ConstructionPhase.Settle);
                        return;
                    }
                    if (FramesInConstructionPhase() >= TestCommandEvaConstruction.UiWaitFrames)
                        FinishConstruction("ERROR", null, "stow-failed", elapsed,
                            $"inventory={DescribeInventory(inv)} volumeCapacityReached={Bool(inv.volumeCapacityReached)} "
                            + $"massCapacityReached={Bool(inv.massCapacityReached)} " + SwapDiag());
                    return;
                }
                case ConstructionPhase.Settle:
                    PollSwapDropped(kerbal);
                    SettleSwap(controller, editor, inv, elapsed, budget);
                    return;
                default:
                    FinishConstruction("ERROR", null, "swap-bad-phase", elapsed, SwapDiag());
                    return;
            }
        }

        /// <summary>Records the dropped vessel once it is loaded: a vessel not seen before
        /// the press carrying exactly one part of the dropped part's name.</summary>
        private void PollSwapDropped(Vessel kerbal)
        {
            if (constructionDroppedVesselPid != 0u || constructionVesselsBeforeDrop == null) return;
            var fresh = new List<DroppedVesselCandidate>();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || constructionVesselsBeforeDrop.Contains(v.persistentId)) continue;
                var protoParts = v.protoVessel != null ? v.protoVessel.protoPartSnapshots : null;
                GroundPartPlacement.ResolveCreatedPartShape(
                    protoParts != null ? protoParts.Count : 0,
                    protoParts != null && protoParts.Count > 0 ? protoParts[0].partName : null,
                    v.parts != null ? v.parts.Count : 0,
                    v.parts != null && v.parts.Count > 0 ? PartName(v.parts[0]) : null,
                    out int count, out string first);
                fresh.Add(new DroppedVesselCandidate { VesselPid = v.persistentId, PartCount = count, FirstPartName = first });
            }
            if (!TestCommandEvaConstruction.IsDropSettled(false, fresh, groundSciPart, out uint droppedPid)) return;
            constructionDroppedVesselPid = droppedPid;
            Vessel dropped = FlightRecorder.FindVesselByPid(droppedPid);
            ParsekLog.Info(Tag, $"evagroundscience swap dropped part={groundSciPart} droppedVesselPid={droppedPid} "
                + $"type={(dropped != null ? dropped.vesselType.ToString() : "?")} "
                + $"distance={(dropped != null && kerbal != null ? Fmt2(Vector3.Distance(dropped.GetWorldPos3D(), kerbal.GetWorldPos3D())) : "?")}");
        }

        private void SettleSwap(EVAConstructionModeController controller, EVAConstructionModeEditor editor,
            ModuleInventoryPart inv, double elapsed, double budget)
        {
            bool stored = TestCommandEvaGroundScience.FindSlotHolding(InventorySlotNames(inv), constructionTargetName) >= 0;
            bool gone = FlightRecorder.FindVesselByPid(constructionTargetVesselPid) == null;
            bool stateHolds = stored && gone && constructionDroppedVesselPid != 0u;
            bool done = stateHolds && editor.SelectedPart == null && !controller.IsOpen;
            groundSciSettledFrames = done ? groundSciSettledFrames + 1 : 0;
            GroundScienceCompletionDecision d = TestCommandEvaConstruction.DecideCompletion(
                elapsed, budget, done, groundSciSettledFrames);
            if (d == GroundScienceCompletionDecision.StillWaiting) return;
            if (d == GroundScienceCompletionDecision.Timeout)
            {
                FinishConstruction("ERROR", null, "swap-settle-timeout", elapsed,
                    $"stored={Bool(stored)} vesselGone={Bool(gone)} droppedVesselPid={constructionDroppedVesselPid} "
                    + SwapDiag());
                return;
            }
            ParsekLog.Info(Tag, $"evagroundscience swap complete part={constructionTargetName} "
                + $"partPid={groundSciTargetPartPid} vessel='{swapTargetVesselName ?? "?"}' vesselPid={constructionTargetVesselPid} "
                + $"vesselPartsBefore={swapVesselPartsBefore.ToString(CultureInfo.InvariantCulture)} "
                + $"dropped={groundSciPart} droppedVesselPid={constructionDroppedVesselPid} "
                + $"presses={constructionPresses.ToString(CultureInfo.InvariantCulture)} "
                + $"slot={constructionKerbalSlot.ToString(CultureInfo.InvariantCulture)} inventory={DescribeInventory(inv)}");
            FinishConstruction("OK", TestCommandEvaConstructionSwap.BuildCompletePayload(constructionTargetName,
                groundSciTargetPartPid, constructionTargetVesselPid, constructionKerbalSlot, constructionPresses,
                groundSciDistance, swapVesselPartsBefore, groundSciPart, constructionDroppedVesselPid), null, elapsed);
        }

        private string SwapDiag()
        {
            EVAConstructionModeController c = EVAConstructionModeController.Instance;
            EVAConstructionModeEditor e = c != null ? c.evaEditor : null;
            EvaConstructionSwapPose pose = EvaConstructionInputInjection.SwapPose;
            return $"phase={constructionPhase} framesInPhase={FramesInConstructionPhase().ToString(CultureInfo.InvariantCulture)} "
                + $"panelOpen={Bool(c != null && c.IsOpen)} mode={(e != null ? e.EVAConstructionMode.ToString() : "?")} "
                + $"held={PartName(e != null ? e.SelectedPart : null)} presses={constructionPresses.ToString(CultureInfo.InvariantCulture)} "
                + $"softLock={Bool(InputLockManager.IsLocked(ControlTypes.EDITOR_SOFT_LOCK))} "
                + $"answered=keyUp:{EvaConstructionInputInjection.KeyUpAnswered.ToString(CultureInfo.InvariantCulture)}"
                + $",pointer:{EvaConstructionInputInjection.PointerAnswered.ToString(CultureInfo.InvariantCulture)}"
                + $",pane:{EvaConstructionInputInjection.PaneAnswered.ToString(CultureInfo.InvariantCulture)}"
                + $",hover:{EvaConstructionInputInjection.HoverAnswered.ToString(CultureInfo.InvariantCulture)}"
                + $",hoveredPart:{EvaConstructionInputInjection.HoveredPartAnswered.ToString(CultureInfo.InvariantCulture)} "
                + $"lastCheck='{(pose != null ? pose.LastLine ?? "<none>" : "<none>")}' "
                + $"poseError='{(pose != null ? pose.LastError ?? "<none>" : "<none>")}'";
        }
    }
}
