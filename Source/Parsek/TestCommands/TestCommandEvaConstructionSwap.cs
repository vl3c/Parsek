using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What the swap pose made of one posed frame.</summary>
    internal enum SwapPoseVerdict
    {
        /// <summary>No attachment, placement valid, nothing in the held part's colliders:
        /// a mouse-up now drops the held part and picks the hovered one up.</summary>
        Ready,

        /// <summary>Stock holds no part.</summary>
        NoHeldPart,

        /// <summary>Stock's own <c>CheckAttach</c> found an attachment at the pose: a mouse-up
        /// would attach the held part, not drop it.</summary>
        AttachPossible,

        /// <summary>Stock's placement rule refuses the held part (it allows neither surface
        /// nor stack attach): <c>DropPartInput</c> would return.</summary>
        PlacementInvalid,

        /// <summary>The held part's trigger colliders touch something other than itself
        /// (stock's own <c>cargoColliders</c> veto clears <c>isPlacementValid</c>).</summary>
        Blocked,
    }

    /// <summary>The pure swap-target verdict.</summary>
    internal enum SwapTargetDecision
    {
        Found,

        /// <summary>No loaded non-EVA vessel carries a part of that name.</summary>
        NotFound,

        /// <summary>Parts of that name exist, but none on a <c>Debris</c> or
        /// <c>DroppedPart</c> vessel (stock's <c>PickupPart</c> gate).</summary>
        NotLoose,

        /// <summary>A loose one exists, but none stock lets a kerbal pick up (has children,
        /// no <c>ModuleCargoPart</c>, or crewed).</summary>
        NotPickable,

        /// <summary>A pickable one exists, but none within construction range.</summary>
        OutOfRange,
    }

    /// <summary>One part a swap could pick up, with the facts stock's
    /// <c>PickupPartInput</c> / <c>PickupPart</c> / <c>CanPartBeEdited</c> test.</summary>
    internal struct SwapCandidate
    {
        public int Index;
        public string PartName;
        public double DistanceMeters;

        /// <summary>The part's vessel is <c>VesselType.Debris</c> or <c>DroppedPart</c>.</summary>
        public bool IsLooseVessel;
        public int ChildCount;
        public bool HasCargoModule;
        public bool HasCrew;
        public int VesselPartCount;
    }

    internal struct SwapTargetChoice
    {
        public SwapTargetDecision Decision;
        public SwapCandidate Candidate;

        /// <summary>The nearest pickable candidate, in range or not;
        /// <see cref="double.MaxValue"/> when none.</summary>
        public double NearestDistanceMeters;
    }

    /// <summary>Per-poll decision while a swap press is pending or has just gone out.</summary>
    internal enum SwapProgress
    {
        /// <summary>The hovered part's vessel is gone and the kerbal holds the hovered part.</summary>
        Taken,

        /// <summary>A press went out less than <see cref="TestCommandEvaConstruction.FramesBetweenPresses"/>
        /// frames ago; let stock act.</summary>
        Wait,

        /// <summary>The kerbal still holds the part he took from his inventory: press (again).</summary>
        KeepPressing,

        /// <summary>The held part went (dropped) but the hovered part was not picked up (its
        /// vessel still stands, or it died and nothing reached the hand within the UI wait).</summary>
        PickupNotTaken,

        /// <summary>The kerbal holds some third part.</summary>
        HeldOther,

        /// <summary>Nothing is held before any press went out.</summary>
        HeldLost,
    }

    /// <summary>
    /// Pure decision core for <c>EvaGroundScience action=swap</c> (todo
    /// EVA-CONSTRUCTION-PICKUP-MULTIPART-LANE, lane EVA-20): the held-part pick-up of a loose
    /// vessel's part in EVA construction. The Unity applier is
    /// <c>ParsekTestCommandAddon.EvaConstructionSwap.cs</c>.
    ///
    /// <para>WHAT STOCK DOES (decompiled KSP 1.12.5 <c>EVAConstructionModeEditor</c>). In
    /// Place mode <c>Update</c> runs <c>UpdatePartPlacementPosition</c>, then <c>AttachInput</c>,
    /// <c>DetachInput</c>, <c>DropPartInput</c>, <c>PickupPartInput</c> on one mouse-up. While a
    /// part is HELD, <c>DetachInput</c> returns at its first line; when <c>CheckAttach</c> found
    /// no attachment, <c>AttachInput</c> does nothing; <c>DropPartInput</c> (on
    /// <c>Input.GetKeyUp(KeyCode.Mouse0)</c>, <c>isPlacementValid</c>, the pointer off the UI,
    /// the weight check) drops the held part as a new <c>DroppedPart</c> vessel
    /// (<c>DropAttachablePart</c>, which clears <c>selectedPart</c>); and in the same frame
    /// <c>PickupPartInput</c> (the same key read, <c>Mouse.HoveredPart</c> within
    /// <c>EVA_CONSTRUCTION_RANGE</c>, the cursor off every PAW / cargo pane, off the panel and
    /// off the UI) calls <c>PickupPart</c>, which, for a hovered part on a <c>Debris</c> /
    /// <c>DroppedPart</c> vessel that <c>CanPartBeEdited</c> passes, hands the part to the
    /// kerbal and calls <c>Die()</c> on the part's WHOLE vessel.</para>
    ///
    /// <para>WHAT THE SEAM CHANGES, and only on one armed frame: the key / pointer / pane /
    /// panel-hover reads inside <c>DropPartInput</c> and <c>PickupPartInput</c> (an IL swap of
    /// each call site, as for attach / detach), and <c>Mouse.HoveredPart</c> itself, written
    /// with the target part by a prefix on <c>PickupPartInput</c> so that stock's two reads in
    /// that method, <c>PickupPart</c>'s own read and Parsek's pick-up scope patch all see the
    /// part a cursor over it would name. Each frame a postfix on
    /// <c>UpdatePartPlacementPosition</c> poses the held part beside the kerbal, away from the
    /// target's vessel, runs stock's own <c>CheckAttach</c> (surface attach off, as for a leaf
    /// that takes no surface attach) and writes stock's own placement rule for a hovered part
    /// (<see cref="IsPlacementValidForHover"/>) and collider veto. Every other guard - the weight
    /// checks, <c>CanPartBeEdited</c>, the range test, the vessel-type gate - stays stock's, and
    /// stock fires every GameEvent.</para>
    /// </summary>
    internal static class TestCommandEvaConstructionSwap
    {
        /// <summary>Horizontal distance from the kerbal at which the held part is posed.</summary>
        internal const double PoseOffsetMeters = 2.0;

        /// <summary>Height above the kerbal's origin at which the held part is posed, so its
        /// colliders clear the ground under him.</summary>
        internal const double PoseLiftMeters = 0.5;

        /// <summary>Non-ready checks at one bearing before the pose turns to the next one.</summary>
        internal const int RePoseChecks = 60;

        /// <summary>The pose bearings, in degrees about the kerbal's up axis from the direction
        /// pointing away from the target's vessel, tried in this order.</summary>
        internal static readonly double[] PoseBearingsDegrees = { 0.0, 90.0, -90.0 };

        /// <summary><c>Input.GetKeyUp(KeyCode)</c>, the mouse-up read of
        /// <c>DropPartInput</c> and <c>PickupPartInput</c>.</summary>
        internal static readonly EvaIlSite KeyUpSite = new EvaIlSite
        {
            Name = "GetKeyUp",
            OpCodes = new[] { System.Reflection.Emit.OpCodes.Call },
            DeclaringType = "UnityEngine.Input",
            Member = "GetKeyUp",
            ParameterCount = 1,
            FirstParameterType = "UnityEngine.KeyCode",
        };

        /// <summary>The reads <c>DropPartInput</c> takes from the mouse and the UI.</summary>
        internal static readonly EvaIlSite[] DropPartInputSites =
        {
            KeyUpSite,
            TestCommandEvaConstruction.PointerOverGameObjectSite,
        };

        /// <summary>The reads <c>PickupPartInput</c> takes from the mouse and the UI
        /// (its two <c>Mouse.HoveredPart</c> reads are answered by writing the field).</summary>
        internal static readonly EvaIlSite[] PickupPartInputSites =
        {
            KeyUpSite,
            TestCommandEvaConstruction.CursorOverPaneSite,
            TestCommandEvaConstruction.PanelHoverSite,
            TestCommandEvaConstruction.PointerOverGameObjectSite,
        };

        /// <summary>Validates the swap args: the held inventory part and the target part name
        /// are both required. Returns false with the refusal reason.</summary>
        internal static bool TryValidateSwapArgs(string part, string target, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(part) || part == "-") { error = "missing-part"; return false; }
            if (string.IsNullOrEmpty(target)) { error = "swap-target-missing"; return false; }
            return true;
        }

        /// <summary>
        /// The part a swap picks up: among candidates named <paramref name="partName"/> on a
        /// loose (<c>Debris</c> / <c>DroppedPart</c>) vessel that stock would let a kerbal pick
        /// up (no children, a cargo part, no crew; <c>PickupPart</c> has no root check), the
        /// NEAREST within <paramref name="rangeMeters"/>; ties keep the lower index.
        /// </summary>
        internal static SwapTargetChoice ChooseSwapTarget(IEnumerable<SwapCandidate> candidates,
            string partName, double rangeMeters)
        {
            var choice = new SwapTargetChoice
            {
                Decision = SwapTargetDecision.NotFound,
                NearestDistanceMeters = double.MaxValue,
            };
            if (candidates == null || string.IsNullOrEmpty(partName)) return choice;
            bool anyNamed = false;
            bool anyLoose = false;
            bool found = false;
            SwapCandidate best = default(SwapCandidate);
            foreach (SwapCandidate c in candidates)
            {
                if (c.PartName != partName) continue;
                anyNamed = true;
                if (!c.IsLooseVessel) continue;
                anyLoose = true;
                if (c.ChildCount > 0 || !c.HasCargoModule || c.HasCrew) continue;
                if (c.DistanceMeters < choice.NearestDistanceMeters)
                    choice.NearestDistanceMeters = c.DistanceMeters;
                if (!(c.DistanceMeters < rangeMeters)) continue;
                if (!found || c.DistanceMeters < best.DistanceMeters
                    || (c.DistanceMeters == best.DistanceMeters && c.Index < best.Index))
                {
                    best = c;
                    found = true;
                }
            }
            if (found)
            {
                choice.Decision = SwapTargetDecision.Found;
                choice.Candidate = best;
            }
            else if (choice.NearestDistanceMeters < double.MaxValue)
            {
                choice.Decision = SwapTargetDecision.OutOfRange;
            }
            else if (anyLoose)
            {
                choice.Decision = SwapTargetDecision.NotPickable;
            }
            else if (anyNamed)
            {
                choice.Decision = SwapTargetDecision.NotLoose;
            }
            return choice;
        }

        /// <summary>The refusal reason token of a swap-target verdict.</summary>
        internal static string SwapRefusalReason(SwapTargetDecision decision)
        {
            switch (decision)
            {
                case SwapTargetDecision.NotFound: return "swap-target-not-found";
                case SwapTargetDecision.NotLoose: return "swap-target-not-loose";
                case SwapTargetDecision.NotPickable: return "swap-target-not-pickable";
                case SwapTargetDecision.OutOfRange: return "out-of-range";
                default: return null;
            }
        }

        /// <summary>
        /// Stock's placement rule in <c>UpdatePartPlacementPosition</c> (decompiled KSP 1.12.5),
        /// before its collider veto: with a hovered part the held part is placeable only when it
        /// allows surface or stack attach; with none it is placeable.
        /// </summary>
        internal static bool IsPlacementValidForHover(bool hoveredPart, bool heldAllowsSrfAttach,
            bool heldAllowsStack)
            => !hoveredPart || heldAllowsSrfAttach || heldAllowsStack;

        /// <summary>
        /// Would a real click on the target surface-attach the held part to it? Stock's
        /// <c>CheckAttach</c> surface branch runs for a held part with a surface attach node
        /// (with surface attach on and no modifier key) and attaches onto a hovered part that
        /// allows it. The swap reproduces the click on a part that does not, so such a target
        /// is refused rather than posed past stock's answer.
        /// </summary>
        internal static bool IsSurfaceAttachTarget(bool heldSrfAttach, bool targetAllowsSrfAttach)
            => heldSrfAttach && targetAllowsSrfAttach;

        /// <summary>One posed frame's verdict, in stock's order: held part, attachment,
        /// placement rule, collider veto.</summary>
        internal static SwapPoseVerdict DecideSwapPose(bool heldPart, bool attachPossible,
            bool placementValid, int blockingColliders)
        {
            if (!heldPart) return SwapPoseVerdict.NoHeldPart;
            if (attachPossible) return SwapPoseVerdict.AttachPossible;
            if (!placementValid) return SwapPoseVerdict.PlacementInvalid;
            if (blockingColliders > 0) return SwapPoseVerdict.Blocked;
            return SwapPoseVerdict.Ready;
        }

        /// <summary>The pose bearing after <paramref name="nonReadyChecks"/> checks that did
        /// not read Ready: each bearing of <see cref="PoseBearingsDegrees"/> for
        /// <see cref="RePoseChecks"/> checks, cycling.</summary>
        internal static double PoseBearingDegrees(int nonReadyChecks)
        {
            if (nonReadyChecks < 0) nonReadyChecks = 0;
            int i = (nonReadyChecks / RePoseChecks) % PoseBearingsDegrees.Length;
            return PoseBearingsDegrees[i];
        }

        /// <summary>
        /// One poll of the press phase. <paramref name="heldPartName"/> is the part stock holds
        /// now (null for none), <paramref name="partName"/> the inventory part the kerbal took
        /// and <paramref name="targetPartName"/> the part he is to pick up.
        /// </summary>
        internal static SwapProgress DecideSwapProgress(bool targetVesselAlive, string heldPartName,
            string partName, string targetPartName, int pressesSoFar, int framesSinceLastPress)
        {
            if (!targetVesselAlive && heldPartName != null
                && string.Equals(heldPartName, targetPartName, StringComparison.Ordinal))
                return SwapProgress.Taken;
            // The vessel died in the press and the hand is empty: stock hands the picked
            // part over through CurrentCargoPart, so give that the panel's own UI wait.
            if (!targetVesselAlive && heldPartName == null && pressesSoFar > 0
                && framesSinceLastPress < TestCommandEvaConstruction.UiWaitFrames)
                return SwapProgress.Wait;
            if (pressesSoFar > 0 && framesSinceLastPress < TestCommandEvaConstruction.FramesBetweenPresses)
                return SwapProgress.Wait;
            if (heldPartName == null)
                return pressesSoFar > 0 ? SwapProgress.PickupNotTaken : SwapProgress.HeldLost;
            if (string.Equals(heldPartName, partName, StringComparison.Ordinal))
                return SwapProgress.KeepPressing;
            return SwapProgress.HeldOther;
        }

        private static string F2(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "nan" : v.ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>The grep-stable per-check line of the swap pose.</summary>
        internal static string FormatSwapCheckLine(int check, SwapPoseVerdict verdict, bool attachPossible,
            string potentialParent, bool placementValid, int blockers, string blockerNames,
            double bearingDegrees, double offsetMeters, string hovered, uint hoveredPid)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "evagroundscience swap check n=" + check.ToString(ic)
                + " verdict=" + verdict
                + " attachPossible=" + (attachPossible ? "true" : "false")
                + " potentialParent=" + (string.IsNullOrEmpty(potentialParent) ? "<none>" : potentialParent)
                + " placementValid=" + (placementValid ? "true" : "false")
                + " blockers=" + blockers.ToString(ic)
                + " blockerNames=" + (string.IsNullOrEmpty(blockerNames) ? "<none>" : blockerNames)
                + " bearing=" + F2(bearingDegrees)
                + " offset=" + F2(offsetMeters)
                + " hovered=" + (string.IsNullOrEmpty(hovered) ? "<none>" : hovered)
                + " hoveredPid=" + hoveredPid.ToString(ic);
        }

        /// <summary>The OK payload of a swap: the shared ground-science fields (the part is
        /// the PICKED part, the vessel its removed vessel), then the removed vessel's part
        /// count, the inventory part that was dropped and the dropped vessel.</summary>
        internal static List<KeyValuePair<string, string>> BuildCompletePayload(
            string pickedPartName, uint pickedPartPid, uint vesselPid, int slot, int presses,
            double distanceMeters, int vesselPartsBefore, string droppedPartName, uint droppedVesselPid)
        {
            List<KeyValuePair<string, string>> payload = TestCommandEvaGroundScience.BuildCompletePayload(
                EvaGroundScienceAction.Swap, pickedPartName, pickedPartPid, vesselPid, slot, presses,
                distanceMeters);
            CultureInfo ic = CultureInfo.InvariantCulture;
            payload.Add(new KeyValuePair<string, string>("vesselParts", vesselPartsBefore.ToString(ic)));
            payload.Add(new KeyValuePair<string, string>("dropped", droppedPartName ?? string.Empty));
            payload.Add(new KeyValuePair<string, string>("droppedVesselPid", droppedVesselPid.ToString(ic)));
            return payload;
        }
    }
}
