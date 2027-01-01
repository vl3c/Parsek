using System;
using UnityEngine;

namespace Parsek
{
    // The part an EVA kerbal holds while placing it (HeldPartTrack; design section 4.14).
    public partial class FlightRecorder
    {
        private HeldPartSamplerState heldPartState;

        internal HeldPartSamplerState HeldPartStateForTesting
        {
            get { return heldPartState; }
            set { heldPartState = value; }
        }

        /// <summary>
        /// Reads what the recorded EVA kerbal holds this physics frame and writes the held-part
        /// samples <see cref="HeldPartTrack.Decide"/> asks for. Two stock holders: the inventory
        /// placement preview (<c>KerbalEVA.PartPlacementMode</c>, the part is
        /// <c>ModuleInventoryPart.SelectedPart</c>, parented to the kerbal and laid on the ground in
        /// front of it) and the EVA construction part (<c>KerbalEVA.InConstructionMode</c>, the part
        /// is <c>EVAConstructionModeEditor.SelectedPart</c>, following the pointer). Both only ever
        /// belong to the ACTIVE kerbal, and the active vessel is the one this recorder samples.
        /// </summary>
        private void CheckHeldPart(Vessel v, Part kerbalPart, KerbalEVA eva, double ut)
        {
            Part held = null;
            string source = null;
            try
            {
                if (eva.PartPlacementMode)
                {
                    ModuleInventoryPart inv = eva.ModuleInventoryPartReference;
                    held = inv != null ? inv.SelectedPart : null;
                    source = HeldPartTrack.SourceInventory;
                }
                else if (eva.InConstructionMode)
                {
                    EVAConstructionModeController controller = EVAConstructionModeController.Instance;
                    EVAConstructionModeEditor editor = controller != null ? controller.evaEditor : null;
                    held = editor != null ? editor.SelectedPart : null;
                    source = HeldPartTrack.SourceConstruction;
                }
                if (held != null && (held.gameObject == null || !held.gameObject.activeInHierarchy))
                    held = null;
            }
            catch (Exception ex)
            {
                held = null;
                ParsekLog.VerboseRateLimited("Recorder", "held-part-read-failed",
                    $"Held part: read failed ({ex.GetType().Name}: {ex.Message}); treated as nothing held", 30.0);
            }

            string partName = null;
            string variant = null;
            Vector3 localPos = Vector3.zero;
            Quaternion localRot = Quaternion.identity;
            if (held != null)
            {
                partName = held.partInfo != null ? held.partInfo.name : null;
                variant = ReadHeldPartVariant(held);
                Transform kerbal = v.transform;
                Quaternion inv = Quaternion.Inverse(kerbal.rotation);
                localPos = inv * (held.transform.position - kerbal.position);
                localRot = inv * held.transform.rotation;
                if (source == HeldPartTrack.SourceConstruction
                    && !HeldPartTrack.IsWithinReach(localPos, GameSettings.EVA_CONSTRUCTION_RANGE))
                {
                    ParsekLog.VerboseRateLimited("Recorder", "held-part-out-of-reach",
                        $"Held part: part='{partName ?? "?"}' not placed near the kerbal yet, not sampled " +
                        HeldPartTrack.FormatPoseForLog(localPos, localRot), 2.0);
                    held = null;
                }
            }

            HeldPartDecision d = HeldPartTrack.Decide(
                heldPartState, held != null, partName, variant, localPos, localRot, ut);
            switch (d)
            {
                case HeldPartDecision.None:
                    return;
                case HeldPartDecision.Release:
                    WriteHeldPartRelease(ut, "let-go");
                    return;
                case HeldPartDecision.Switch:
                    WriteHeldPartRelease(ut, "switch");
                    WriteHeldPartPose(ut, true, partName, variant, source, localPos, localRot, kerbalPart);
                    return;
                case HeldPartDecision.Start:
                    WriteHeldPartPose(ut, true, partName, variant, source, localPos, localRot, kerbalPart);
                    return;
                case HeldPartDecision.Pose:
                    WriteHeldPartPose(ut, false, partName, variant, source, localPos, localRot, kerbalPart);
                    return;
            }
        }

        private static string ReadHeldPartVariant(Part held)
        {
            try
            {
                ModulePartVariants variants = held.variants;
                if (variants == null || variants.variantList == null || variants.variantList.Count == 0)
                    return null;
                PartVariant selected = variants.SelectedVariant;
                return selected != null && !string.IsNullOrEmpty(selected.Name) ? selected.Name : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void WriteHeldPartPose(double ut, bool startsHold, string partName, string variant,
            string source, Vector3 localPos, Quaternion localRot, Part kerbalPart)
        {
            SegmentEvents.Add(HeldPartTrack.BuildPoseEvent(ut, partName, variant, source, localPos, localRot));
            heldPartState = HeldPartTrack.AfterPose(
                heldPartState, startsHold, partName, variant, source, localPos, localRot, ut);
            if (startsHold)
            {
                ParsekLog.Info("Recorder",
                    $"Held part: start part='{partName}' variant='{variant ?? ""}' src={source} " +
                    $"kerbal='{kerbalPart?.vessel?.vesselName ?? "?"}' kerbalPid={kerbalPart?.persistentId ?? 0u} " +
                    $"ut={ut.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} " +
                    HeldPartTrack.FormatPoseForLog(localPos, localRot));
            }
            else
            {
                ParsekLog.VerboseRateLimited("Recorder", "held-part-pose",
                    $"Held part: pose part='{partName}' n={heldPartState.samples} " +
                    HeldPartTrack.FormatPoseForLog(localPos, localRot), 2.0);
            }
        }

        private void WriteHeldPartRelease(double ut, string reason)
        {
            if (!heldPartState.holding) return;
            SegmentEvents.Add(HeldPartTrack.BuildReleaseEvent(ut, heldPartState.part));
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.Info("Recorder",
                $"Held part: released part='{heldPartState.part}' src={heldPartState.source} reason={reason} " +
                $"samples={heldPartState.samples} heldSeconds={(ut - heldPartState.holdStartUT).ToString("F2", ic)} " +
                $"ut={ut.ToString("F2", ic)}");
            heldPartState = default(HeldPartSamplerState);
        }

        /// <summary>A recording that stops, or leaves this recorder for the background recorder
        /// (a vessel switch, a far watch handover), while its kerbal holds a part closes the hold
        /// there: the background recorder samples no held part, so an open hold would show the
        /// part on the ghost until the recording ends.</summary>
        private void CloseHeldPartAtStop(string reason = "recording-stop")
        {
            if (!heldPartState.holding) return;
            WriteHeldPartRelease(ReadUniversalTimeForHeldPart(), reason);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadUniversalTimeForHeldPart()
        {
            return Planetarium.GetUniversalTime();
        }
    }
}
