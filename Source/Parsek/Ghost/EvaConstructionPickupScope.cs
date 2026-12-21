using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The witness of an EVA construction pick-up: which part stock is picking up, and off
    /// which vessel, for exactly the duration of one <c>EVAConstructionModeEditor.PickupPart</c>
    /// call. Opened by <c>EvaConstructionPickupScopePatch</c>'s prefix and closed by its
    /// finalizer (even when stock throws); read by
    /// <see cref="VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore"/> at the
    /// <c>onVesselWillDestroy</c> that <c>PickupPart</c>'s own <c>hoveredPart.vessel.Die()</c>
    /// raises synchronously inside the call.
    ///
    /// <para><b>Why a scope and not a state read at the destroy seam.</b> Decompiled KSP
    /// 1.12.5, <c>PickupPart</c> runs, in this order: (1) <c>hoveredPart.protoPartSnapshot =
    /// new ProtoPartSnapshot(hoveredPart, pv)</c> = S; (2) <c>CurrentCargoPart =
    /// CreatePartFromInventory(S)</c>, which points <c>S.partRef</c> at the new cargo part;
    /// (3) <c>BackupPart(hoveredPart, null, droppedPart: true)</c>, whose
    /// <c>backedUpPart.protoPartSnapshot = new ProtoPartSnapshot(part, ...)</c> runs the
    /// snapshot constructor's <c>partRef.protoPartSnapshot = this</c> and so points the hovered
    /// part at a fresh snapshot T whose <c>partRef</c> is the hovered part again; (4)
    /// <c>hoveredPart.vessel.Die()</c>. At the destroy seam no part of the dying vessel is tied
    /// to the held cargo part any more, so no object state read there tells a pick-up from a
    /// crash. Only the call itself does.</para>
    ///
    /// <para>The fields are typed <see cref="object"/> because the match is reference identity
    /// only; it also lets the headless suite drive the scope with stand-in objects.</para>
    /// </summary>
    internal static class EvaConstructionPickupScope
    {
        internal const string Tag = "Disassembly";

        private static bool open;
        private static object scopeVessel;
        private static uint scopeVesselPid;
        private static object scopePart;
        private static uint scopePartPid;
        private static string scopePartName;

        /// <summary>True while a <c>PickupPart</c> call runs.</summary>
        internal static bool IsOpen => open;

        internal static void Open(object vessel, uint vesselPid, object part, uint partPid, string partName)
        {
            if (open)
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Pick-up scope opened while one was open (vesselPid={0} partPid={1}); " +
                    "the new call replaces it", scopeVesselPid, scopePartPid));
            open = true;
            scopeVessel = vessel;
            scopeVesselPid = vesselPid;
            scopePart = part;
            scopePartPid = partPid;
            scopePartName = partName;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Pick-up scope opened: part='{0}' partPid={1} vesselPid={2}",
                partName ?? "(null)", partPid, vesselPid));
        }

        internal static void Close()
        {
            if (!open) return;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Pick-up scope closed: part='{0}' partPid={1} vesselPid={2}",
                scopePartName ?? "(null)", scopePartPid, scopeVesselPid));
            Clear();
        }

        /// <summary>
        /// PURE: the index in the dying vessel's parts of the part the open scope is picking up,
        /// or -1. A witness only when a scope is open, the dying vessel IS the scope's vessel
        /// (same object and same pid) and the scope's part is one of its parts (by reference).
        /// A death outside the scope, or of another vessel inside it, is no witness.
        /// </summary>
        internal static int ResolvePickedPartIndex(
            bool scopeIsOpen,
            object pickupVessel,
            uint pickupVesselPid,
            object pickupPart,
            object dyingVessel,
            uint dyingVesselPid,
            int partCount,
            Func<int, object> partAt)
        {
            if (!scopeIsOpen || pickupVessel == null || pickupPart == null || dyingVessel == null)
                return -1;
            if (!ReferenceEquals(pickupVessel, dyingVessel) || pickupVesselPid != dyingVesselPid)
                return -1;
            if (partAt == null) return -1;
            for (int i = 0; i < partCount; i++)
            {
                if (ReferenceEquals(partAt(i), pickupPart)) return i;
            }
            return -1;
        }

        /// <summary>
        /// The live read: <see cref="ResolvePickedPartIndex(bool, object, uint, object, object, uint, int, Func{int, object})"/>
        /// over the current scope. Logs a death that happens inside the scope without being
        /// its vessel's, so a reader can see the scope was open and why it did not count.
        /// </summary>
        internal static int ResolvePickedPartIndex(
            object dyingVessel, uint dyingVesselPid, int partCount, Func<int, object> partAt)
        {
            int index = ResolvePickedPartIndex(open, scopeVessel, scopeVesselPid, scopePart,
                dyingVessel, dyingVesselPid, partCount, partAt);
            if (open && index < 0)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Pick-up scope open (vesselPid={0} partPid={1}) but the dying vessel pid={2} " +
                    "is not its vessel or lacks its part: no witness",
                    scopeVesselPid, scopePartPid, dyingVesselPid));
            return index;
        }

        internal static void ResetForTesting()
        {
            Clear();
        }

        private static void Clear()
        {
            open = false;
            scopeVessel = null;
            scopeVesselPid = 0u;
            scopePart = null;
            scopePartPid = 0u;
            scopePartName = null;
        }
    }
}
