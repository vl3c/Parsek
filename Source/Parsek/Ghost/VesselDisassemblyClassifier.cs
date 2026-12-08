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

        /// <summary>True when a part of the dying vessel is the source of the held cargo
        /// part (see <see cref="VesselDisassemblyClassifier.FindPickedPartIndex"/>).</summary>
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
    /// crew). It replaces the hovered part's <c>protoPartSnapshot</c> with a fresh
    /// <c>ProtoPartSnapshot</c>, assigns
    /// <c>UIPartActionControllerInventory.Instance.CurrentCargoPart =
    /// CreatePartFromInventory(snapshot)</c> and only THEN calls
    /// <c>hoveredPart.vessel.Die()</c>, which fires <c>onVesselWillDestroy</c> first and
    /// then destroys every part's GameObject: no <c>onPartDie</c>, no explosion. So at the
    /// destroy seam the held cargo part already exists and the picked part's snapshot
    /// <c>partRef</c> points at it.</para>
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
    /// <para><b>Why the other candidate witnesses do not work.</b>
    /// <c>persistentId</c> matching is unusable:
    /// <c>ProtoPartSnapshot.ConfigurePart</c> re-pids the created cargo part against
    /// the still-live original, so the two pids differ BY CONSTRUCTION.
    /// <c>GameEvents.OnEVAConstructionModePartDetached</c> never fires on this path,
    /// and <c>ConstructionEventType.PartPicked</c> fires AFTER <c>Die()</c>. Object
    /// identity between a dying part's <c>protoPartSnapshot.partRef</c> and
    /// <c>CurrentCargoPart</c> is the only synchronous positive, and it needs no
    /// Harmony patch. A genuine destruction never carries it: a cargo part taken from
    /// an inventory was built from the inventory's stored snapshot, which belongs to no
    /// live part, and a part detached from the vessel is the cargo part itself and is
    /// no longer in the vessel's <c>parts</c> (<c>Part.disconnect</c>).</para>
    /// </summary>
    internal static class VesselDisassemblyClassifier
    {
        /// <summary>
        /// PURE decision over the extracted evidence. All conjuncts are required:
        ///
        /// <list type="bullet">
        ///   <item><description><paramref name="evaConstructionModeOpen"/> - the pickup
        ///   path only runs while the EVA construction panel is open, so a crash that
        ///   happens to coincide with a stale cargo reference cannot pass.</description></item>
        ///   <item><description><paramref name="pickedPartIndex"/> names a part of the
        ///   dying vessel (0 &lt;= index &lt; <paramref name="partCount"/>) whose proto
        ///   snapshot points at the part KSP just handed to the kerbal: the positive
        ///   evidence that this death IS the pickup. Any part count: stock removes the
        ///   picked part's whole vessel (see the type comment).</description></item>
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
        /// PURE witness search: the index of the first part (of <paramref name="count"/>)
        /// whose proto snapshot's <c>partRef</c> is <paramref name="heldCargo"/> while the
        /// part itself is not, or -1. Only <c>PickupPart</c> builds the held cargo part from
        /// a live part's own snapshot; a detached part held as cargo is the part itself
        /// (excluded here, and gone from the vessel anyway). The accessors return the
        /// part and its snapshot's <c>partRef</c> (null when the part has no snapshot).
        /// </summary>
        internal static int FindPickedPartIndex(
            int count,
            Func<int, object> partAt,
            Func<int, object> snapshotPartRefAt,
            object heldCargo)
        {
            if (heldCargo == null || partAt == null || snapshotPartRefAt == null) return -1;
            for (int i = 0; i < count; i++)
            {
                object part = partAt(i);
                if (part == null || ReferenceEquals(part, heldCargo)) continue;
                if (ReferenceEquals(snapshotPartRefAt(i), heldCargo)) return i;
            }
            return -1;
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
        /// Live read of the two KSP UI singletons plus the dying vessel's own parts.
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

                if (evidence.EvaConstructionModeOpen && evidence.PartCount > 0)
                {
                    var inventoryController = UIPartActionControllerInventory.Instance;
                    Part heldCargo = inventoryController != null
                        ? inventoryController.CurrentCargoPart
                        : null;
                    // Unity's overloaded null test: a destroyed cargo part is no witness.
                    object cargo = heldCargo != null ? heldCargo : null;
                    var parts = v.parts;
                    int index = FindPickedPartIndex(
                        evidence.PartCount,
                        i => parts[i],
                        i => parts[i] != null && parts[i].protoPartSnapshot != null
                            ? parts[i].protoPartSnapshot.partRef
                            : null,
                        cargo);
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
        /// Live classification: read the evidence, then decide. Fails closed to
        /// <see cref="VesselDeathKind.Destroyed"/> on an unreadable state.
        /// </summary>
        internal static VesselDeathKind ClassifyLiveVesselDeath(Vessel v, out VesselDeathEvidence evidence)
        {
            if (!TryReadVesselDeathEvidenceCore(v, out evidence))
                return VesselDeathKind.Destroyed;
            return ClassifyVesselDeath(evidence);
        }
    }
}
