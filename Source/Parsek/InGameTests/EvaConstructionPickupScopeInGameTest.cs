using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live half of the EVA construction pick-up witness (todo SEALED-FATE-RULINGS-2026-11-30,
    /// the multi-part pick-up bullet). Stock's <c>EVAConstructionModeEditor.PickupPart</c> kills
    /// the picked part's vessel inside the call, and by then no object state ties the dying
    /// vessel to the held part (its <c>BackupPart</c> re-points the snapshot), so the pocket
    /// classifier reads a Harmony scope around the call. This cell proves, on the batch's own
    /// live vessel, that the prefix and finalizer are attached to <c>PickupPart</c>, that the
    /// patch's <c>OpenFor</c> opens the scope from a real <see cref="Part"/>, and that the live
    /// evidence read (<see cref="VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore"/>)
    /// names that part only while the scope is open and only for its own vessel. It kills
    /// nothing: calling <c>Die()</c> on a real vessel needs an EVA kerbal recording with the
    /// construction panel open, which a batch host does not have; the decision past the read
    /// is pure and pinned headlessly (<c>DisassembledTerminalStateTests</c>).
    /// </summary>
    public class EvaConstructionPickupScopeInGameTest
    {
        private const string Tag = "TestRunner";

        [InGameTest(Category = "FlightIntegration", Scene = GameScenes.FLIGHT,
            Description = "EVA construction pick-up scope: patched onto PickupPart, and the live death-evidence read names the picked part only inside it, for its own vessel")]
        public void PickupScope_PatchedAndReadLive()
        {
            MethodBase target = AccessTools.Method(typeof(EVAConstructionModeEditor), "PickupPart");
            InGameAssert.IsNotNull(target, "EVAConstructionModeEditor.PickupPart not found");
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            InGameAssert.IsNotNull(info, "no Harmony patch on EVAConstructionModeEditor.PickupPart");
            InGameAssert.IsTrue(
                info.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(EvaConstructionPickupScopePatch)),
                "EvaConstructionPickupScopePatch prefix is not attached to PickupPart");
            InGameAssert.IsTrue(
                info.Finalizers.Any(p => p.PatchMethod.DeclaringType == typeof(EvaConstructionPickupScopePatch)),
                "EvaConstructionPickupScopePatch finalizer is not attached to PickupPart");

            Vessel vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || vessel.parts == null || vessel.parts.Count == 0)
            {
                InGameAssert.Skip("needs an active vessel with parts");
                return;
            }
            InGameAssert.IsFalse(EvaConstructionPickupScope.IsOpen,
                "the pick-up scope is open outside any PickupPart call");

            int expected = vessel.parts.Count - 1;
            Part picked = vessel.parts[expected];
            Vessel other = FindOtherRealVessel(vessel);

            VesselDeathEvidence evidence;
            InGameAssert.IsTrue(VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore(vessel, out evidence),
                "death-evidence read failed before the scope");
            InGameAssert.IsFalse(evidence.HasPickedPart, "a witness with no scope open");

            bool opened = EvaConstructionPickupScopePatch.OpenFor(picked);
            try
            {
                InGameAssert.IsTrue(opened, "OpenFor did not open the scope for a live part");
                InGameAssert.IsTrue(VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore(vessel, out evidence),
                    "death-evidence read failed inside the scope");
                InGameAssert.IsTrue(evidence.HasPickedPart, "no witness for the scope's own vessel");
                InGameAssert.AreEqual(expected, evidence.PickedPartIndex,
                    "the witness names another part than the one picked");
                InGameAssert.AreEqual(vessel.parts.Count, evidence.PartCount, "part count");

                if (other != null)
                {
                    VesselDeathEvidence otherEvidence;
                    InGameAssert.IsTrue(VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore(other, out otherEvidence),
                        "death-evidence read failed for the other vessel");
                    InGameAssert.IsFalse(otherEvidence.HasPickedPart,
                        "another vessel dying inside the scope read as the pick-up");
                }
            }
            finally
            {
                EvaConstructionPickupScope.Close();
            }

            InGameAssert.IsTrue(VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore(vessel, out evidence),
                "death-evidence read failed after the scope");
            InGameAssert.IsFalse(evidence.HasPickedPart, "a witness after the scope closed");

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "EVA pick-up scope live read: vessel pid={0} parts={1} pickedIndex={2} otherVessel={3}",
                vessel.persistentId, vessel.parts.Count, expected,
                other != null ? other.persistentId.ToString(CultureInfo.InvariantCulture) : "none"));
        }

        private static Vessel FindOtherRealVessel(Vessel active)
        {
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v == active) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                if (v.parts == null || v.parts.Count == 0) continue;
                return v;
            }
            return null;
        }
    }
}
