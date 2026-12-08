using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Why a vessel died. KSP raises the same <c>onVesselWillDestroy</c> signal for a
    /// crash and for the EVA-construction pocket, so Parsek has to tell them apart at
    /// the destroy seam or seal both as <see cref="TerminalState.Destroyed"/>.
    /// </summary>
    internal enum VesselDeathKind
    {
        Destroyed = 0,
        Disassembled = 1,
    }

    /// <summary>
    /// The same-frame evidence read off the live KSP objects at
    /// <c>onVesselWillDestroy</c>. Extracted so the decision itself stays pure.
    /// </summary>
    internal struct VesselDeathEvidence
    {
        public bool EvaConstructionModeOpen;
        public int PartCount;

        /// <summary>True when the dying vessel is the one an open EVA construction pick-up
        /// scope is picking a part off (see <see cref="EvaConstructionPickupScope"/>).</summary>
        public bool HasPickedPart;

        /// <summary>Index in the dying vessel's <c>parts</c> of that part; meaningful only
        /// when <see cref="HasPickedPart"/> is true.</summary>
        public int PickedPartIndex;

        /// <summary>Crew aboard the dying vessel.</summary>
        public int CrewCount;
    }

    /// <summary>
    /// Detects the one death that is not a loss: a <c>DroppedPart</c> / <c>Debris</c>
    /// vessel removed by stock because the kerbal picked one of its parts up during EVA
    /// construction.
    ///
    /// <para><b>The KSP path (decompiled 1.12.5).</b>
    /// <c>EVAConstructionModeEditor.PickupPart()</c> is gated on the hovered part's
    /// vessel being <c>VesselType.DroppedPart</c> or <c>VesselType.Debris</c> and on
    /// <c>CanPartBeEdited(hoveredPart, false)</c> (a cargo part with no children and no
    /// crew). It builds the held cargo part from a fresh snapshot of the hovered part,
    /// backs the hovered part up, and then calls <c>hoveredPart.vessel.Die()</c>, which
    /// fires <c>onVesselWillDestroy</c> first and then destroys every part's GameObject:
    /// no <c>onPartDie</c>, no explosion.</para>
    ///
    /// <para><b>The whole vessel goes, whatever its part count.</b> <c>PickupPart</c>
    /// has no root check, and <c>Die()</c> takes the hovered part's whole vessel. A
    /// childless leaf of a multi-part loose vessel reaches it: in Place mode
    /// <c>Update()</c> runs <c>AttachInput</c>, <c>DetachInput</c>,
    /// <c>DropPartInput</c>, <c>PickupPartInput</c> on one mouse-up. With empty hands
    /// <c>DetachInput</c> takes a non-root leaf first (and its <c>DetachPart</c> sets
    /// <c>selectedPart</c>, so <c>PickupPartInput</c> returns): that is a detach, the
    /// vessel lives on. But with a part HELD, <c>DetachInput</c> returns at its first line
    /// (<c>selectedPart != null</c>), <c>Mouse.CheckHoveredPart</c> skips the held
    /// <c>CARGO</c>-state part so the hovered part is the leaf behind the cursor, and
    /// <c>UpdatePartPlacementPosition</c> sets <c>isPlacementValid</c> when the held part
    /// allows surface or stack attach. When <c>CheckAttach</c> finds no attachment,
    /// <c>AttachInput</c> does nothing, <c>DropPartInput</c> drops the held part
    /// (<c>DropAttachablePart</c> -> <c>DestroyHeldPart</c> clears <c>selectedPart</c>),
    /// and <c>PickupPartInput</c>, in the same frame, picks the leaf up and kills its
    /// whole vessel. The other parts are deleted with it, not stored.</para>
    ///
    /// <para><b>Why crew keeps the death a destruction.</b> <c>CanPartBeEdited</c>
    /// refuses a part with <c>protoModuleCrew.Count &gt; 0</c>, so the picked part is
    /// never crewed, and a one-part vessel picked up never carries crew. A multi-part
    /// vessel could (a crewed vessel the player typed as Debris), and stock kills that
    /// crew with the vessel: a loss, kept <see cref="VesselDeathKind.Destroyed"/>. So a
    /// Disassembled recording still has no crew aboard, which is what keeps
    /// <c>KerbalsModule.InferCrewEndState</c>'s final default branch - the one that
    /// would fold Disassembled in with the intact situations and answer
    /// <c>Aboard</c>/<c>Dead</c> - unreachable for this state.</para>
    ///
    /// <para><b>The witness is the call, not object state.</b> At the destroy seam no
    /// object state tells the pick-up from a crash. <c>persistentId</c> matching is
    /// unusable: <c>ProtoPartSnapshot.ConfigurePart</c> re-pids the created cargo part
    /// against the still-live original, so the two pids differ BY CONSTRUCTION. The
    /// picked part's <c>protoPartSnapshot.partRef</c> does point at the held cargo part
    /// for a moment, but <c>BackupPart</c> runs before <c>Die()</c> and builds another
    /// snapshot of the hovered part, whose constructor points
    /// <c>hoveredPart.protoPartSnapshot</c> back at a snapshot of the hovered part itself
    /// (see <see cref="EvaConstructionPickupScope"/>), so that tie is gone when
    /// <c>onVesselWillDestroy</c> fires, for every pick-up.
    /// <c>GameEvents.OnEVAConstructionModePartDetached</c> never fires on this path, and
    /// <c>ConstructionEventType.PartPicked</c> fires AFTER <c>Die()</c>. So a Harmony
    /// scope around <c>PickupPart</c> records the part and the vessel stock is picking up,
    /// and the witness is "the dying vessel is that vessel, and the part is one of its
    /// parts" (<see cref="EvaConstructionPickupScope.ResolvePickedPartIndex(bool, object, uint, object, object, uint, int, Func{int, object})"/>).
    /// A crash or collision, one part or many, happens outside that call, and another
    /// vessel dying inside it is not the scope's vessel.</para>
    /// </summary>
    internal static class VesselDisassemblyClassifier
    {
        /// <summary>
        /// PURE decision over the extracted evidence. All conjuncts are required:
        ///
        /// <list type="bullet">
        ///   <item><description><paramref name="evaConstructionModeOpen"/> - the pickup
        ///   path only runs while the EVA construction panel is open; a second, independent
        ///   check beside the scope witness.</description></item>
        ///   <item><description><paramref name="pickedPartIndex"/> names a part of the
        ///   dying vessel (0 &lt;= index &lt; <paramref name="partCount"/>) that the open
        ///   <c>PickupPart</c> scope is picking up: the positive evidence that this death IS
        ///   the pickup. Any part count: stock removes the picked part's whole vessel (see
        ///   the type comment).</description></item>
        ///   <item><description><paramref name="crewCount"/> == 0 - crew dying with the
        ///   vessel is a loss (see the type comment).</description></item>
        /// </list>
        ///
        /// Anything else is <see cref="VesselDeathKind.Destroyed"/>: the classifier
        /// fails CLOSED, so an unreadable or unexpected state keeps today's behavior.
        /// </summary>
        internal static VesselDeathKind ClassifyVesselDeath(
            bool evaConstructionModeOpen,
            int partCount,
            int pickedPartIndex,
            int crewCount)
        {
            if (!evaConstructionModeOpen) return VesselDeathKind.Destroyed;
            if (pickedPartIndex < 0 || pickedPartIndex >= partCount) return VesselDeathKind.Destroyed;
            if (crewCount != 0) return VesselDeathKind.Destroyed;
            return VesselDeathKind.Disassembled;
        }

        /// <summary>Convenience overload over a captured <see cref="VesselDeathEvidence"/>.</summary>
        internal static VesselDeathKind ClassifyVesselDeath(VesselDeathEvidence evidence)
        {
            return ClassifyVesselDeath(
                evidence.EvaConstructionModeOpen,
                evidence.PartCount,
                evidence.HasPickedPart ? evidence.PickedPartIndex : -1,
                evidence.CrewCount);
        }

        /// <summary>
        /// The <c>reason=</c> token of the in-tree stamp's <c>Recording terminal:</c> line:
        /// <c>last-part-stored</c> when the vessel's one part went into the inventory,
        /// <c>part-stored-vessel-removed</c> when stock removed a multi-part vessel with it.
        /// </summary>
        internal static string PocketLogReason(int partCount)
        {
            return partCount > 1 ? "part-stored-vessel-removed" : "last-part-stored";
        }

        /// <summary>
        /// Live read of the EVA construction panel singleton, the dying vessel's own parts
        /// and the open <see cref="EvaConstructionPickupScope"/>. The witness is read
        /// whether or not the panel is open (the pure decision still requires it), so the
        /// in-game cell can prove the live read without an EVA kerbal.
        /// <see cref="MethodImplOptions.NoInlining"/> keeps the static-field touches
        /// out of the caller's JIT unit: mono runs a failing type initializer at JIT
        /// of the CALLING method, so an inlined read would take the headless suite
        /// down with it (same contract as
        /// <c>RecordingStore.ReadUnityApplicationIsPlayingCore</c>).
        ///
        /// Returns false when the evidence could not be read at all; the caller then
        /// treats the death as an ordinary destruction.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadVesselDeathEvidenceCore(Vessel v, out VesselDeathEvidence evidence)
        {
            evidence = default(VesselDeathEvidence);
            if (v == null) return false;

            try
            {
                var modeController = EVAConstructionModeController.Instance;
                evidence.EvaConstructionModeOpen = modeController != null && modeController.IsOpen;

                evidence.PartCount = v.parts != null ? v.parts.Count : 0;
                evidence.CrewCount = v.GetCrewCount();
                evidence.PickedPartIndex = -1;

                if (evidence.PartCount > 0)
                {
                    var parts = v.parts;
                    int index = EvaConstructionPickupScope.ResolvePickedPartIndex(
                        v, v.persistentId, evidence.PartCount, i => parts[i]);
                    evidence.HasPickedPart = index >= 0;
                    evidence.PickedPartIndex = index;
                }

                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Disassembly",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Death-evidence read failed for pid={0} vessel='{1}' - treating as Destroyed: {2}",
                        v.persistentId,
                        v.vesselName ?? "(null)",
                        ex.Message));
                evidence = default(VesselDeathEvidence);
                return false;
            }
        }

        /// <summary>
        /// The Info line of a death inside a <c>PickupPart</c> scope: the evidence and the
        /// answer, so a reader sees a pick-up that stayed Destroyed (panel closed, crew).
        /// </summary>
        internal static string FormatPickupDeathClassifiedLog(
            uint pid, string vesselName, VesselDeathEvidence evidence, VesselDeathKind kind)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Pick-up death classified: pid={0} vessel='{1}' parts={2} pickedIndex={3} " +
                "panelOpen={4} crew={5} -> {6}",
                pid,
                string.IsNullOrEmpty(vesselName) ? "(null)" : vesselName,
                evidence.PartCount,
                evidence.HasPickedPart ? evidence.PickedPartIndex : -1,
                evidence.EvaConstructionModeOpen,
                evidence.CrewCount,
                kind);
        }

        /// <summary>
        /// Live classification: read the evidence, then decide. Fails closed to
        /// <see cref="VesselDeathKind.Destroyed"/> on an unreadable state.
        /// </summary>
        internal static VesselDeathKind ClassifyLiveVesselDeath(Vessel v, out VesselDeathEvidence evidence)
        {
            if (!TryReadVesselDeathEvidenceCore(v, out evidence))
                return VesselDeathKind.Destroyed;
            VesselDeathKind kind = ClassifyVesselDeath(evidence);
            if (evidence.HasPickedPart)
                ParsekLog.Info("Disassembly", FormatPickupDeathClassifiedLog(
                    v.persistentId, v.vesselName, evidence, kind));
            return kind;
        }
    }
}
