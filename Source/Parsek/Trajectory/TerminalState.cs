namespace Parsek
{
    public enum TerminalState
    {
        Orbiting   = 0,
        Landed     = 1,
        Splashed   = 2,
        SubOrbital = 3,
        Destroyed  = 4,
        Recovered  = 5,
        Docked     = 6,
        Boarded    = 7,

        /// <summary>
        /// The vessel ended because a kerbal pocketed one of its parts during EVA
        /// construction: usually its LAST remaining part; when a multi-part loose
        /// vessel's leaf is picked up, stock deletes the other parts with the vessel
        /// (<c>VesselDisassemblyClassifier</c>). KSP destroys the vessel on that path
        /// exactly as it does for a crash, so the death is told apart only by a scope
        /// around stock's <c>PickupPart</c> call (<c>EvaConstructionPickupScope</c>),
        /// inside which it dies. The outcome is the opposite of a crash: a
        /// deliberate disassembly, not a loss. Per the 2026-09-02 inventory ruling a
        /// vessel whose core is stored in an inventory HAS ENDED ITS MISSION, and
        /// from then on the part is generic cargo.
        ///
        /// <para>Not a recovery: no funds, science or reputation are involved. The
        /// ledger's recovery correlator (<c>LedgerOrchestrator.AddVesselRecoveryCostActions</c>)
        /// keys strictly on <see cref="Recovered"/>, and the resurrection/retirement
        /// eligibility walk accepts a post-commit recovery row only on a terminal that left
        /// the vessel in the world (<c>ResurrectionRetirementEligibility.VesselOutlivedTerminal</c>),
        /// so this value cannot reach either.</para>
        ///
        /// <para>Purely additive: appending an enum member renames no key, adds no
        /// field and changes no binary layout, so it is NOT a schema change and
        /// <c>RecordingStore.CurrentRecordingSchemaGeneration</c> stays 4 (operator
        /// ruling, 2026-09-06).</para>
        /// </summary>
        Disassembled = 8
    }
}
